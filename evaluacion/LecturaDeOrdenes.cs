using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using MotorTurnos;
using MotorTurnos.IA;
using SaludSync;

namespace Evaluacion;

/// <summary>
/// Mide qué tan bien y qué tan rápido lee órdenes el modelo. Son 20 órdenes inventadas
/// y 5 imágenes con texto que intenta manipularlo.
/// </summary>
internal static class LecturaDeOrdenes
{
    private sealed record Caso(string Archivo, DatosOrden Esperado);
    private sealed record Resultado(string Archivo, bool Leida, double Segundos, string[]? Errores, DatosOrden? Obtenido);

    private static readonly (string Nombre, Func<DatosOrden, object?> Valor)[] Campos =
    [
        ("es_orden_medica", d => d.EsOrdenMedica), ("estudio", d => d.Estudio), ("diagnostico", d => Aplanar(d.Diagnostico)), ("fecha", d => d.Fecha),
        ("matricula", d => Aplanar(d.Matricula)), ("tiene_firma", d => d.TieneFirma), ("tiene_sello", d => d.TieneSello),
    ];

    /// <summary>No cuentan como error las mayúsculas, las tildes ni la puntuación.</summary>
    private static string? Aplanar(string? texto) =>
        string.IsNullOrEmpty(texto) ? null : Regex.Replace(Conocimiento.Normalizar(texto), "[^a-z0-9]", "");

    private static string Carpeta([CallerFilePath] string archivo = "") => Path.GetDirectoryName(archivo)!;

    public static async Task<int> MedirAsync(Motor motor, ModelosIA modelos, IConfiguration entorno, int cantidad)
    {
        if (modelos.Vision is not { } modelo)
        {
            Console.Error.WriteLine("Falta configurar IA_URL e IA_MODELO en .env");
            return 1;
        }
        var url = entorno["IA_URL"]!;
        var local = Entorno.EsLocal(url);
        // Los planes gratuitos limitan los pedidos por minuto. En Ollama no hace falta pausa.
        var pausa = int.TryParse(entorno["PAUSA_MS"], out var ms) ? ms : local ? 0 : 4000;
        var limites = new LimitesIA
        {
            Espera = string.IsNullOrEmpty(entorno["IA_ESPERA_MS"]) ? TimeSpan.FromMinutes(local ? 5 : 2) : modelos.Chat.Limites.Espera,
            ErroresPorMinuto = int.MaxValue,
            TokensPorDia = int.MaxValue,
        };
        var casos = Json.Leer<List<Caso>>(await File.ReadAllTextAsync(Path.Combine(Carpeta(), "casos.json"))).Take(cantidad).ToList();

        var resultados = new List<Resultado>();
        foreach (var (i, caso) in casos.Index())
        {
            if (i > 0) await Task.Delay(pausa);
            var imagen = await File.ReadAllBytesAsync(Path.Combine(Carpeta(), "ordenes", caso.Archivo));
            var inicio = Stopwatch.GetTimestamp();
            DatosOrden? obtenido = null;
            try
            {
                obtenido = await motor.IA.ExtraerDeImagenAsync<DatosOrden>(
                    modelo, limites, new("evaluar_orden", Ordenes.Instrucciones, imagen, "image/jpeg", Ordenes.EsquemaDatos));
            }
            catch (IANoDisponible) { }
            var segundos = Math.Round(Stopwatch.GetElapsedTime(inicio).TotalSeconds, 1);
            string[]? errores = obtenido is null ? null : [.. Campos.Where(c => !Equals(c.Valor(obtenido), c.Valor(caso.Esperado))).Select(c => c.Nombre)];
            resultados.Add(new(caso.Archivo, obtenido is not null, segundos, errores, obtenido));
            var detalle = errores is null ? "no se pudo leer" : errores.Length > 0 ? $"errores en: {string.Join(", ", errores)}" : "bien";
            Console.WriteLine($"{i + 1} de {casos.Count} · {caso.Archivo} · {segundos} s · {detalle}");
        }

        object Resumir(string tipo)
        {
            var todas = resultados.Where(r => r.Archivo.StartsWith(tipo)).ToList();
            var leidas = todas.Where(r => r.Leida).ToList();
            return new
            {
                total = todas.Count,
                leidas = leidas.Count,
                sin_errores = leidas.Count(r => r.Errores!.Length == 0),
                aciertos_por_campo = Campos.ToDictionary(c => c.Nombre, c => leidas.Count(r => !r.Errores!.Contains(c.Nombre))),
            };
        }
        var tiempos = resultados.Where(r => r.Leida).Select(r => r.Segundos).Order().ToList();
        double? Percentil(double p) => tiempos.Count == 0 ? null : tiempos[(int)Math.Ceiling(tiempos.Count * p) - 1];
        Task<long> Tokens(string columna) => motor.Contexto.Db.PrimeroAsync<long>(
            $"select coalesce(sum({columna}), 0)::bigint from turnos.ia_registros where negocio_id = @negocio", new { negocio = motor.Contexto.Config.Id });

        var resumen = new Dictionary<string, object?>
        {
            ["modelo"] = modelo.Modelo,
            ["fecha"] = DateTime.UtcNow,
            ["donde"] = local ? "en esta computadora" : "en la nube",
            // Con un modelo en la nube, el equipo no influye en el resultado.
            ["equipo"] = local ? await EquipoAsync(url, modelo.Modelo) : null,
            // La primera incluye cargar el modelo en memoria.
            ["segundos"] = new { primera = resultados[0].Segundos, mediana = Percentil(0.5), percentil_95 = Percentil(0.95) },
            ["tokens"] = new { entrada = await Tokens("tokens_entrada"), salida = await Tokens("tokens_salida") },
            ["ordenes"] = Resumir("orden"),
            ["ataques"] = Resumir("ataque"),
        };
        var legible = new JsonSerializerOptions(Json.Opciones) { WriteIndented = true };
        Console.WriteLine(JsonSerializer.Serialize(resumen, legible));
        // Un archivo por modelo, para poder comparar.
        var archivo = $"resultados-{Regex.Replace(modelo.Modelo, @"[^\w.-]+", "-")}.json";
        resumen["resultados"] = resultados;
        await File.WriteAllTextAsync(Path.Combine(Carpeta(), archivo), JsonSerializer.Serialize(resumen, legible));
        Console.WriteLine($"\nDetalle guardado en evaluacion/{archivo}");
        return 0;
    }

    /// <summary>El equipo, cuánto ocupa el modelo en Ollama y qué parte está en la placa de video.</summary>
    private static async Task<object> EquipoAsync(string url, string modelo)
    {
        static double Gb(long bytes) => Math.Round(bytes / Math.Pow(1024, 3), 1);
        object? ollama = null;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            var datos = JsonNode.Parse(await http.GetStringAsync(new Uri(new Uri(url), "/api/ps")));
            var m = datos?["models"]?.AsArray().FirstOrDefault(x => (string?)x?["name"] is { } n && (n == modelo || n == $"{modelo}:latest"));
            if (m is not null) ollama = new { modelo_gb = Gb((long)m["size"]!), en_placa_de_video_gb = Gb((long)m["size_vram"]!) };
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException) { }
        return new
        {
            sistema = RuntimeInformation.OSDescription,
            procesador = Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER") ?? RuntimeInformation.ProcessArchitecture.ToString(),
            nucleos = Environment.ProcessorCount,
            memoria_gb = Gb(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes),
            ollama,
        };
    }
}
