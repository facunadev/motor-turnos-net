using System.Globalization;
using System.Text.RegularExpressions;
using MotorTurnos;
using MotorTurnos.IA;

namespace SaludSync;

/// <param name="Vision">Modelo que lee las fotos de las órdenes. null = se cargan a mano.</param>
public sealed record ModelosIA(OpcionesAsistente Chat, IProveedorIA? Vision);

/// <summary>Traduce las variables de entorno (ver .env.example) a la configuración del motor.</summary>
public static partial class Entorno
{
    private const string BaseLocal = "postgres://turnos:turnos@localhost:5433/turnos";
    private const string SecretoLocal = "solo-para-desarrollo";

    /// <summary>Carga el archivo .env de la raíz del repositorio, si existe. No pisa lo que ya esté definido.</summary>
    public static void CargarArchivo()
    {
        var carpeta = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (carpeta is not null && !File.Exists(Path.Combine(carpeta.FullName, ".env.example"))) carpeta = carpeta.Parent;
        var archivo = Path.Combine(carpeta?.FullName ?? "", ".env");
        if (!File.Exists(archivo)) return;
        foreach (var linea in File.ReadLines(archivo).Select(l => l.Trim()).Where(l => l != "" && !l.StartsWith('#')))
        {
            var partes = linea.Split('=', 2);
            if (partes.Length < 2 || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(partes[0].Trim()))) continue;
            Environment.SetEnvironmentVariable(partes[0].Trim(), partes[1].Trim().Trim('"'));
        }
    }

    private static string? Leer(this IConfiguration c, string nombre) => string.IsNullOrWhiteSpace(c[nombre]) ? null : c[nombre];

    private static string Exigir(this IConfiguration c, string nombre) =>
        c.Leer(nombre) ?? throw new InvalidOperationException($"Falta la variable de entorno {nombre}");

    /// <summary>En desarrollo hay valores por defecto; en producción, si falta algo, no arranca.</summary>
    public static Contexto CrearContexto(IConfiguration c, bool produccion, ILogger log) => new()
    {
        Config = Negocio.Config,
        Db = CrearBase(c, produccion),
        Secreto = produccion ? c.Exigir("SECRETO") : c.Leer("SECRETO") ?? SecretoLocal,
        UrlBase = (produccion ? c.Exigir("URL_BASE") : c.Leer("URL_BASE") ?? "http://localhost:5173").TrimEnd('/'),
        Log = log,
    };

    public static BaseDatos CrearBase(IConfiguration c, bool produccion) => new(
        produccion ? c.Exigir("DATABASE_URL") : c.Leer("DATABASE_URL") ?? BaseLocal,
        certificado: LeerCertificado(c["DATABASE_CA"]));

    /// <summary>IA_MODELO_VISION es opcional: sirve cuando el modelo de chat no lee imágenes.</summary>
    public static ModelosIA CrearModelos(IConfiguration c)
    {
        var url = c.Leer("IA_URL");
        var clave = c.Leer("IA_CLAVE");
        var milisegundos = double.TryParse(c.Leer("IA_ESPERA_MS"), CultureInfo.InvariantCulture, out var ms) ? ms : EsLocal(url) ? 180_000 : 20_000;
        var limites = new LimitesIA { Espera = TimeSpan.FromMilliseconds(milisegundos) };
        var embeddings = c.Leer("IA_MODELO_EMBEDDINGS");
        var recuperacion = new OpcionesRecuperacion
        {
            Embeddings = url is not null && embeddings is not null ? new ProveedorEmbeddingsCompatible(url, embeddings, clave) : null,
            Limites = limites,
        };
        if (double.TryParse(c.Leer("IA_UMBRAL"), CultureInfo.InvariantCulture, out var umbral)) recuperacion = recuperacion with { Umbral = umbral };

        var chat = Crear(c.Leer("IA_MODELO"));
        return new(new() { Proveedor = chat, Recuperacion = recuperacion, Limites = limites }, Crear(c.Leer("IA_MODELO_VISION")) ?? chat);

        IProveedorIA? Crear(string? modelo) =>
            url is null || modelo is null ? null : new ProveedorCompatible(url, modelo, clave, c.Leer("IA_RAZONAMIENTO"));
    }

    /// <summary>Un modelo en la propia computadora puede tardar bastante más que uno en la nube.</summary>
    public static bool EsLocal(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Host is "localhost" or "127.0.0.1" or "host.docker.internal";

    [GeneratedRegex("-----BEGIN CERTIFICATE-----(.*?)-----END CERTIFICATE-----", RegexOptions.Singleline)]
    private static partial Regex Certificado();

    [GeneratedRegex(@"\\[rn]|\s")]
    private static partial Regex Saltos();

    /// <summary>
    /// Rearma el certificado de DATABASE_CA. Al pegarlo en un panel, los saltos de línea
    /// pueden quedar como espacios o como "\n" escrito, y TLS no lo aceptaría.
    /// </summary>
    public static string? LeerCertificado(string? valor)
    {
        if (string.IsNullOrWhiteSpace(valor)) return null;
        var bloques = Certificado().Matches(valor);
        if (bloques.Count == 0)
        {
            throw new InvalidOperationException("DATABASE_CA no tiene un certificado completo, de BEGIN CERTIFICATE a END CERTIFICATE");
        }
        return string.Concat(bloques.Select(b =>
        {
            var lineas = Saltos().Replace(b.Groups[1].Value, "").Chunk(64).Select(l => new string(l));
            return string.Join('\n', ["-----BEGIN CERTIFICATE-----", .. lineas, "-----END CERTIFICATE-----", ""]);
        }));
    }
}
