using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using MotorTurnos;

namespace SaludSync;

/// <summary>Lo que se aplica a todos los pedidos, antes de llegar a cada ruta.</summary>
public static partial class Proteccion
{
    [GeneratedRegex("(/ofertas/)[^/]+")]
    private static partial Regex Token();

    /// <summary>El token de una oferta da acceso a un turno: no puede quedar en los logs.</summary>
    private static string Ruta(HttpContext http) => Token().Replace(http.Request.Path.Value ?? "", "$1:token");

    public static Task Cabeceras(HttpContext http, RequestDelegate siguiente)
    {
        var c = http.Response.Headers;
        c.ContentSecurityPolicy =
            "default-src 'self'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
        c.XContentTypeOptions = "nosniff";
        c.XFrameOptions = "DENY";
        c["Referrer-Policy"] = "no-referrer";
        if (http.Request.Path.StartsWithSegments("/api")) c.CacheControl = "no-store";
        return siguiente(http);
    }

    public static async Task Registrar(HttpContext http, RequestDelegate siguiente)
    {
        var inicio = Stopwatch.GetTimestamp();
        await siguiente(http);
        if (!http.Request.Path.StartsWithSegments("/api")) return;
        Log(http).LogInformation("{Metodo} {Ruta} {Estado} {Ms} ms",
            http.Request.Method, Ruta(http), http.Response.StatusCode, (int)Stopwatch.GetElapsedTime(inicio).TotalMilliseconds);
    }

    /// <summary>Convierte cualquier error en una respuesta clara. El detalle queda en el servidor.</summary>
    public static async Task Errores(HttpContext http, RequestDelegate siguiente)
    {
        try
        {
            await siguiente(http);
            // ASP.NET corta los cuerpos demasiado grandes sin lanzar un error ni explicar el motivo.
            if (http.Response is { StatusCode: 413, HasStarted: false }) await ContestarAsync(http, 413, "muy_grande", "El pedido es demasiado grande.");
        }
        catch (Exception e) when (!http.Response.HasStarted)
        {
            var (estado, codigo, mensaje) = e switch
            {
                ErrorTurnos t => (t.Estado, t.Codigo, t.Message),
                BadHttpRequestException or JsonException => (400, "datos_invalidos", "Hay datos inválidos. Revisalos y probá de nuevo."),
                _ => (500, "interno", "Tuvimos un problema. Probá de nuevo en un momento."),
            };
            if (estado == 500) Log(http).LogError(e, "Error en {Ruta}", Ruta(http));
            await ContestarAsync(http, estado, codigo, mensaje);
        }
    }

    private static Task ContestarAsync(HttpContext http, int estado, string codigo, string mensaje)
    {
        http.Response.StatusCode = estado;
        return http.Response.WriteAsJsonAsync(new { error = mensaje, codigo });
    }

    /// <summary>Defensa contra CSRF, además de la cookie SameSite: solo se aceptan cambios pedidos desde el propio sitio.</summary>
    public static Task Origen(HttpContext http, RequestDelegate siguiente)
    {
        var origen = http.Request.Headers.Origin.ToString();
        if (origen != "" && !HttpMethods.IsGet(http.Request.Method) && !HttpMethods.IsHead(http.Request.Method))
        {
            var sitio = http.RequestServices.GetRequiredService<Motor>().Contexto.UrlBase;
            var propio = Uri.TryCreate(origen, UriKind.Absolute, out var u)
                && (u.Authority == http.Request.Host.Value || origen == sitio);
            if (!propio) throw new ErrorTurnos("origen_invalido", "Pedido rechazado.", 403);
        }
        return siguiente(http);
    }

    public static async Task Preparar(HttpContext http, RequestDelegate siguiente)
    {
        if (http.Request.Path.StartsWithSegments("/api"))
        {
            try
            {
                await http.RequestServices.GetRequiredService<Preparacion>().AsegurarAsync();
            }
            catch (Exception e)
            {
                Log(http).LogError(e, "La base no está disponible");
                throw new ErrorTurnos("sin_base", "El servicio no está disponible. Probá de nuevo en un momento.", 503);
            }
        }
        await siguiente(http);
    }

    /// <summary>Revisa los valores de los datos recibidos, ya convertidos, antes de ejecutar la ruta.</summary>
    public static ValueTask<object?> Validar(EndpointFilterInvocationContext pedido, EndpointFilterDelegate siguiente)
    {
        if (pedido.Arguments.OfType<IValidable>().Any(d => !d.EsValido()))
        {
            throw new ErrorTurnos("datos_invalidos", "Hay datos inválidos. Revisalos y probá de nuevo.", 400);
        }
        return siguiente(pedido);
    }

    private static ILogger Log(HttpContext http) => http.RequestServices.GetRequiredService<ILogger<Motor>>();
}
