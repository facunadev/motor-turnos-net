using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MotorTurnos.IA;
using MotorTurnos.Pruebas;

namespace SaludSync.Pruebas;

/// <summary>SaludSync completo, con el servidor web real, una base propia y sin salir a internet.</summary>
public sealed class Sitio : WebApplicationFactory<Program>
{
    private readonly BaseTemporal _base;
    private readonly TimeProvider _reloj;
    private readonly ModelosIA _modelos;
    private readonly string _entorno;

    private Sitio(BaseTemporal b, TimeProvider reloj, ModelosIA modelos, string entorno)
    {
        (_base, _reloj, _modelos, _entorno) = (b, reloj, modelos, entorno);
        UseKestrel(0);
    }

    /// <summary>Lunes a las 08:00 en Buenos Aires: siempre hay turnos a más de 24 horas.</summary>
    public static readonly DateTime Lunes = new(2027, 1, 4, 11, 0, 0, DateTimeKind.Utc);

    public Uri Direccion => ClientOptions.BaseAddress;

    /// <param name="reloj">null = detenido en el lunes de prueba.</param>
    /// <param name="sqlPrevio">Se ejecuta antes de arrancar, para probar una base que ya tenía algo.</param>
    public static async Task<Sitio> CrearAsync(
        IProveedorIA? chat = null, IProveedorIA? vision = null, TimeProvider? reloj = null, string entorno = "Production", string? sqlPrevio = null)
    {
        var b = await BaseTemporal.CrearAsync();
        if (sqlPrevio is not null) await b.Db.EjecutarAsync(sqlPrevio);
        var sitio = new Sitio(b, reloj ?? new RelojFijo(Lunes), new(new() { Proveedor = chat }, vision), entorno);
        sitio.StartServer();
        return sitio;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(_entorno);
        builder.ConfigureLogging(l => l.ClearProviders());
        builder.ConfigureTestServices(s =>
        {
            s.AddSingleton(_modelos);
            s.AddSingleton(new Contexto
            {
                Config = Negocio.Config,
                Db = _base.Db,
                Secreto = "secreto-de-prueba",
                UrlBase = "http://sitio.prueba",
                Reloj = _reloj,
            });
        });
    }

    public async Task<Respuesta> Pedir(string metodo, string ruta, string? cookie = null, object? cuerpo = null, string? origen = null)
    {
        using var cliente = new HttpClient(new HttpClientHandler { UseCookies = false }) { BaseAddress = Direccion };
        using var pedido = new HttpRequestMessage(new(metodo), $"/api{ruta}");
        if (cookie is not null) pedido.Headers.Add("cookie", cookie);
        if (origen is not null) pedido.Headers.Add("origin", origen);
        if (cuerpo is not null) pedido.Content = JsonContent.Create(cuerpo, options: Json.Opciones);
        using var r = await cliente.SendAsync(pedido);
        var tipo = r.Content.Headers.ContentType?.MediaType;
        var datos = tipo == "application/json" ? JsonNode.Parse(await r.Content.ReadAsStringAsync()) : null;
        return new(r.StatusCode, datos, tipo, r.Headers.TryGetValues("set-cookie", out var c) ? c.Single() : "");
    }

    public async Task<string> Entrar(string documento, string pin)
    {
        var r = await Pedir("POST", "/sesion", cuerpo: new { documento, pin });
        Assert.Equal(HttpStatusCode.OK, r.Estado);
        Assert.Contains("httponly", r.Cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", r.Cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", r.Cookie, StringComparison.OrdinalIgnoreCase);
        return r.Cookie.Split(';')[0];
    }

    public Task<string> Marta() => Entrar("10000001", "1111");
    public Task<string> Julian() => Entrar("10000002", "2222");
    public Task<string> Recepcion() => Entrar("90000001", "9999");
    public Task<string> Admin() => Entrar("90000002", "8888");

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _base.DisposeAsync();
    }
}

public sealed record Respuesta(HttpStatusCode Estado, JsonNode? Datos, string? Tipo, string Cookie)
{
    public string? Codigo => (string?)Datos?["codigo"];

    public void Es(int estado, string? codigo = null) => Assert.Equal((estado, codigo), ((int)Estado, codigo is null ? null : Codigo));
}
