using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MotorTurnos;

/// <summary>Datos que llegan de afuera (la web o el modelo) y se revisan antes de usarlos.</summary>
public interface IValidable
{
    bool EsValido();
}

public static class Json
{
    /// <summary>El mismo formato para la API, la base y los modelos. Rechaza datos faltantes o de otro tipo.</summary>
    public static readonly JsonSerializerOptions Opciones = Configurar(new JsonSerializerOptions());

    public static JsonSerializerOptions Configurar(JsonSerializerOptions o)
    {
        o.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        o.PropertyNameCaseInsensitive = false;
        o.NumberHandling = JsonNumberHandling.Strict;
        o.RespectNullableAnnotations = true;
        o.RespectRequiredConstructorParameters = true;
        // PostgreSQL reordena las claves de jsonb, así que "tipo" puede no venir primero.
        o.AllowOutOfOrderMetadataProperties = true;
        // Deja las tildes como están. Es seguro porque nunca se inserta dentro de HTML.
        o.Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping;
        o.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false));
        return o;
    }

    public static string Escribir<T>(T valor) => JsonSerializer.Serialize(valor, Opciones);

    public static T Leer<T>(string texto) =>
        JsonSerializer.Deserialize<T>(texto, Opciones) ?? throw new JsonException("Falta el contenido");

    /// <summary>Lee y además exige que los valores estén dentro de lo permitido.</summary>
    public static T LeerValido<T>(string texto) where T : IValidable
    {
        var valor = Leer<T>(texto);
        return valor.EsValido() ? valor : throw new JsonException("Hay valores fuera de lo permitido");
    }
}

/// <summary>Los enums se guardan como texto en minúsculas: ListaEspera es "lista_espera".</summary>
public static class Enums
{
    public static string Texto<T>(this T valor) where T : struct, Enum =>
        JsonNamingPolicy.SnakeCaseLower.ConvertName(valor.ToString());

    public static T Leer<T>(string texto) where T : struct, Enum => Tabla<T>.Valores[texto];

    private static class Tabla<T> where T : struct, Enum
    {
        public static readonly Dictionary<string, T> Valores = Enum.GetValues<T>().ToDictionary(v => v.Texto());
    }
}
