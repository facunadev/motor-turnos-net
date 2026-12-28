using System.Text.Json.Nodes;
using Microsoft.Playwright;
using MotorTurnos.IA;
using SaludSync.Pruebas;
using static Microsoft.Playwright.Assertions;

namespace SaludSync.Navegador;

/// <summary>Recorre la web ya construida (npm run build) con una base vacía y un modelo falso.</summary>
public sealed class RecorridoPruebas : IAsyncLifetime
{
    /// <summary>Nunca contesta: solo termina si alguien corta la llamada, que es lo que se quiere comprobar.</summary>
    private sealed class ModeloMudo : IProveedorIA
    {
        public string Modelo => "falso";
        public async Task<RespuestaIA> CompletarAsync(PedidoIA pedido, CancellationToken cancelar)
        {
            await Task.Delay(Timeout.Infinite, cancelar);
            return new(new JsonObject(), 0, 0);
        }
    }

    private Sitio _sitio = null!;
    private IPlaywright _playwright = null!;
    private IBrowser _navegador = null!;
    private IPage _pagina = null!;

    public async ValueTask InitializeAsync()
    {
        _sitio = await Sitio.CrearAsync(chat: new ModeloMudo(), reloj: TimeProvider.System, entorno: "Development");
        _playwright = await Playwright.CreateAsync();
        // Para usar un Chromium que ya está instalado en lugar del que descarga Playwright.
        var ruta = Environment.GetEnvironmentVariable("CHROMIUM");
        _navegador = await _playwright.Chromium.LaunchAsync(new() { ExecutablePath = string.IsNullOrEmpty(ruta) ? null : ruta });
        _pagina = await _navegador.NewPageAsync(new()
        {
            BaseURL = _sitio.Direccion.ToString(),
            Locale = "es-AR",
            TimezoneId = "America/Argentina/Buenos_Aires",
        });
    }

    public async ValueTask DisposeAsync()
    {
        await _navegador.DisposeAsync();
        _playwright.Dispose();
        await _sitio.DisposeAsync();
    }

    private static ILocator Boton(ILocator donde, string nombre) => donde.GetByRole(AriaRole.Button, new() { Name = nombre, Exact = true });

    private ILocator Boton(string nombre) => Boton(_pagina.Locator("body"), nombre);

    private async Task Entrar(string documento, string pin)
    {
        await _pagina.GotoAsync("/");
        await _pagina.GetByLabel("Documento").FillAsync(documento);
        await _pagina.GetByLabel("PIN").FillAsync(pin);
        await Boton("Ingresar").ClickAsync();
    }

    [Fact]
    public async Task UnPacientePideUnTurnoYLoCancela()
    {
        await Entrar("10000002", "2222");
        await Expect(_pagina.GetByText("Todavía no tenés turnos.")).ToBeVisibleAsync();

        await Boton("Cardiología").ClickAsync();
        // El último horario a la vista está a más de 24 horas, así que se puede cancelar.
        await _pagina.Locator(".horas button").Last.ClickAsync();
        await Boton("Confirmar turno").ClickAsync();
        await Expect(_pagina.GetByText("Turno confirmado: Cardiología")).ToBeVisibleAsync();

        var proximos = _pagina.GetByRole(AriaRole.Region, new() { Name = "Tus próximos turnos" });
        await Expect(proximos.Locator(".tarjeta")).ToContainTextAsync("Cardiología");
        await proximos.GetByRole(AriaRole.Button, new() { Name = "Cancelar turno" }).ClickAsync();
        await proximos.GetByRole(AriaRole.Button, new() { Name = "Sí, cancelar" }).ClickAsync();
        await Expect(_pagina.GetByText("Turno cancelado.")).ToBeVisibleAsync();
        await Expect(proximos.GetByText("Todavía no tenés turnos.")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task DetenerLiberaElChatYCortaLaLlamadaAlModeloEnElServidor()
    {
        await Entrar("10000001", "1111");
        var chat = _pagina.GetByRole(AriaRole.Complementary, new() { Name = "Asistente Sol" });
        var caja = chat.GetByLabel("Mensaje para Sol");
        await caja.FillAsync("Necesito un turno con cardiología");
        await Boton(chat, "Enviar").ClickAsync();
        await Expect(chat.GetByText("Buscando…")).ToBeVisibleAsync();
        // Se espera a que el servidor ya esté consultando al modelo.
        await _pagina.WaitForTimeoutAsync(500);
        await Boton(chat, "Detener").ClickAsync();

        await Expect(chat.GetByText("Buscando…")).ToBeHiddenAsync();
        await Expect(chat.GetByText("Detenida")).ToBeVisibleAsync();
        await Expect(caja).ToHaveValueAsync("Necesito un turno con cardiología");

        // El servidor también tiene que haberla cortado: el equipo la ve como detenida.
        await _pagina.WaitForTimeoutAsync(1000);
        await Boton("Salir").ClickAsync();
        await Entrar("90000001", "9999");
        await Boton("Uso de IA").ClickAsync();
        await Expect(_pagina.GetByRole(AriaRole.Cell, new() { Name = "Detenida" })).ToBeVisibleAsync();
    }
}
