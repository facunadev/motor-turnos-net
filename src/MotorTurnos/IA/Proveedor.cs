using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MotorTurnos.IA;

/// <param name="Mensajes">Conversación en formato "chat completions".</param>
/// <param name="Esquema">JSON Schema que tiene que cumplir la respuesta.</param>
public sealed record PedidoIA(IReadOnlyList<object> Mensajes, IReadOnlyList<object>? Herramientas = null, JsonNode? Esquema = null);

public sealed record LlamadaIA(string Id, string Nombre, string Argumentos);

/// <param name="Mensaje">Tal cual llegó: Gemini agrega campos propios que hay que reenviarle.</param>
public sealed record RespuestaIA(JsonObject Mensaje, int TokensEntrada, int TokensSalida)
{
    public string Texto => Mensaje["content"] is JsonValue v && v.TryGetValue<string>(out var texto) ? texto : "";

    public IReadOnlyList<LlamadaIA> Llamadas { get; } = Mensaje["tool_calls"] is JsonArray llamadas
        ? [.. llamadas.Select(x => new LlamadaIA(
            (string?)x!["id"] ?? "", (string?)x["function"]?["name"] ?? "", (string?)x["function"]?["arguments"] ?? ""))]
        : [];
}

public interface IProveedorIA
{
    string Modelo { get; }
    Task<RespuestaIA> CompletarAsync(PedidoIA pedido, CancellationToken cancelar);
}

public interface IProveedorEmbeddings
{
    string Modelo { get; }
    /// <summary>Convierte textos en listas de números: dos textos de significado parecido dan listas parecidas.</summary>
    Task<(float[][] Vectores, int Tokens)> VectorizarAsync(IReadOnlyList<string> textos, CancellationToken cancelar);
}

/// <summary>
/// Habla el formato "chat completions", que entienden Gemini, OpenAI, Groq y
/// también Ollama. Pasar de la nube a un modelo local es cambiar tres variables.
/// </summary>
public sealed class ProveedorCompatible(string url, string modelo, string? clave = null, string? razonamiento = null) : IProveedorIA
{
    public string Modelo => modelo;

    public async Task<RespuestaIA> CompletarAsync(PedidoIA pedido, CancellationToken cancelar)
    {
        var cuerpo = new Dictionary<string, object> { ["model"] = modelo, ["messages"] = pedido.Mensajes };
        if (!string.IsNullOrEmpty(razonamiento)) cuerpo["reasoning_effort"] = razonamiento;
        if (pedido.Herramientas is { Count: > 0 }) cuerpo["tools"] = pedido.Herramientas;
        if (pedido.Esquema is not null)
        {
            cuerpo["response_format"] = new { type = "json_schema", json_schema = new { name = "respuesta", schema = pedido.Esquema, strict = true } };
        }
        var datos = await Http.PedirAsync(url, "chat/completions", clave, cuerpo, cancelar);
        var mensaje = datos["choices"]?[0]?["message"] as JsonObject
            ?? throw new InvalidOperationException("La respuesta del modelo llegó vacía");
        return new(mensaje, (int?)datos["usage"]?["prompt_tokens"] ?? 0, (int?)datos["usage"]?["completion_tokens"] ?? 0);
    }
}

public sealed class ProveedorEmbeddingsCompatible(string url, string modelo, string? clave = null) : IProveedorEmbeddings
{
    public string Modelo => modelo;

    public async Task<(float[][] Vectores, int Tokens)> VectorizarAsync(IReadOnlyList<string> textos, CancellationToken cancelar)
    {
        var datos = await Http.PedirAsync(url, "embeddings", clave, new { model = modelo, input = textos }, cancelar);
        var vectores = (datos["data"] as JsonArray ?? []).Select(d => d?["embedding"].Deserialize<float[]>() ?? []).ToArray();
        // Algunos modelos juntan todos los textos en un solo vector: eso no sirve para buscar.
        if (vectores.Length != textos.Count || vectores.Any(v => v.Length == 0))
        {
            throw new InvalidOperationException($"Se pidieron {textos.Count} vectores y llegaron {vectores.Length}");
        }
        return (vectores, (int?)datos["usage"]?["prompt_tokens"] ?? 0);
    }
}

internal static class Http
{
    // Uno para todo el proceso, como recomienda .NET. El tiempo máximo lo pone ControlIA.
    private static readonly HttpClient Cliente = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
    {
        Timeout = Timeout.InfiniteTimeSpan,
    };

    public static async Task<JsonNode> PedirAsync(string url, string ruta, string? clave, object cuerpo, CancellationToken cancelar)
    {
        using var pedido = new HttpRequestMessage(HttpMethod.Post, $"{url.TrimEnd('/')}/{ruta}")
        {
            Content = JsonContent.Create(cuerpo, options: Json.Opciones),
        };
        if (!string.IsNullOrEmpty(clave)) pedido.Headers.Authorization = new AuthenticationHeaderValue("Bearer", clave);
        using var r = await Cliente.SendAsync(pedido, cancelar);
        var texto = await r.Content.ReadAsStringAsync(cancelar);
        if (!r.IsSuccessStatusCode) throw new HttpRequestException($"HTTP {(int)r.StatusCode}: {texto[..Math.Min(texto.Length, 300)]}");
        return JsonNode.Parse(texto) ?? throw new InvalidOperationException("La respuesta del modelo llegó vacía");
    }
}
