using System.Collections.Concurrent;
using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using MotorTurnos.IA;

namespace MotorTurnos.Pruebas;

/// <summary>Servidor local que imita la API de un modelo, para probar el recorrido completo sin gastar tokens.</summary>
public sealed class ModeloFalso : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly ConcurrentQueue<JsonNode> _pedidos = new();

    /// <param name="guion">Recibe el número de pedido, desde 1, y devuelve el mensaje. null = contesta con un error 500.</param>
    private ModeloFalso(Func<int, object?> guion)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0));
        _app = builder.Build();
        _app.MapPost("/v1/chat/completions", async (HttpRequest r) =>
        {
            _pedidos.Enqueue((await JsonNode.ParseAsync(r.Body))!);
            return guion(_pedidos.Count) is { } mensaje
                ? Results.Json(new { choices = new[] { new { message = mensaje } }, usage = new { prompt_tokens = 100, completion_tokens = 20 } })
                : Results.StatusCode(500);
        });
        _app.MapPost("/lento/chat/completions", async (HttpContext http) =>
        {
            // Recibe el pedido y no contesta nunca: solo termina si se corta la conexión.
            LentoRecibido.SetResult();
            try { await Task.Delay(Timeout.Infinite, http.RequestAborted); } catch (OperationCanceledException) { }
            LentoCortado.SetResult();
        });
    }

    public TaskCompletionSource LentoRecibido { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource LentoCortado { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public JsonNode[] Pedidos => [.. _pedidos];
    public IProveedorIA Proveedor => new ProveedorCompatible($"{_app.Urls.First()}/v1/", "falso", "x");
    public IProveedorIA Lento => new ProveedorCompatible($"{_app.Urls.First()}/lento", "lento");

    public static async Task<ModeloFalso> CrearAsync(Func<int, object?> guion)
    {
        var m = new ModeloFalso(guion);
        await m._app.StartAsync();
        return m;
    }

    public static object Decir(string texto) => new { role = "assistant", content = texto };

    public static object Llamar(string nombre, string argumentos) => new
    {
        role = "assistant",
        content = (string?)null,
        tool_calls = new[] { new { id = "a1", type = "function", function = new { name = nombre, arguments = argumentos } } },
    };

    public ValueTask DisposeAsync() => _app.DisposeAsync();
}
