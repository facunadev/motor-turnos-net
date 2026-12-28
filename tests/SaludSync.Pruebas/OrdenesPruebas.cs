using System.Text;
using System.Text.Json.Nodes;
using MotorTurnos.IA;

namespace SaludSync.Pruebas;

public class OrdenesPruebas
{
    private static readonly DatosOrden Buena = new(true, Estudio.EcografiaAbdominal, "Dolor abdominal", new(2026, 12, 20), "MN 12345", true, true);
    private static readonly byte[] Jpg = [0xff, 0xd8, 0xff, 0xe0, 1, 2, 3];

    /// <summary>Contesta siempre lo que la prueba le indique.</summary>
    private sealed class Lector : IProveedorIA
    {
        public string Respuesta { get; set; } = "";
        public string Modelo => "falso";
        public Task<RespuestaIA> CompletarAsync(PedidoIA pedido, CancellationToken cancelar) =>
            Task.FromResult(new RespuestaIA(new JsonObject { ["role"] = "assistant", ["content"] = Respuesta }, 1, 1));
    }

    [Fact]
    public void LasReglasDeLaOrdenDanSiempreElMismoResultado()
    {
        static string[] Textos(DatosOrden d) => [.. Ordenes.Revisar(d, new(2027, 1, 4)).Select(a => a.Texto)];
        Assert.Empty(Textos(Buena));
        Assert.Empty(Textos(Buena with { Fecha = new(2026, 11, 5) })); // justo 60 días
        Assert.Equal(["Se emitió hace más de 60 días."], Textos(Buena with { Fecha = new(2026, 11, 4) }));
        Assert.Equal(["La fecha es posterior a hoy."], Textos(Buena with { Fecha = new(2027, 1, 5) }));
        Assert.Equal(["Falta el diagnóstico.", "Falta la firma."], Textos(Buena with { TieneFirma = false, Diagnostico = " " }));
    }

    [Fact]
    public async Task LaIALeeLaOrdenPeroLaApruebaUnaPersona()
    {
        var lector = new Lector { Respuesta = $"```json\n{Json.Escribir(Buena)}\n```" };
        await using var s = await Sitio.CrearAsync(vision: lector);
        var (marta, julian, equipo) = (await s.Marta(), await s.Julian(), await s.Recepcion());
        Task<Respuesta> Subir(byte[] imagen) => s.Pedir("POST", "/ordenes", marta, new { plan = "azul", imagen });

        var orden = await Subir(Jpg);
        orden.Es(201);
        var d = orden.Datos!;
        Assert.Equal(("en_revision", true, 0, "Ecografía abdominal"), ((string)d["estado"]!, (bool)d["leidaPorIA"]!, d["alertas"]!.AsArray().Count, (string)d["estudio"]!));
        Assert.Equal(("ecografia_abdominal", "2026-12-20", true), ((string)d["datos"]!["estudio"]!, (string)d["datos"]!["fecha"]!, (bool)d["datos"]!["tiene_firma"]!));
        var ruta = $"/equipo/ordenes/{d["id"]}";
        (await s.Pedir("POST", ruta, marta, new { aprobar = true, datos = Buena })).Es(403);
        (await s.Pedir("GET", $"/ordenes/{d["id"]}/imagen", julian)).Es(404);
        Assert.Equal("image/jpeg", (await s.Pedir("GET", $"/ordenes/{d["id"]}/imagen", equipo)).Tipo);

        Task<Respuesta> Resolver(bool aprobar, DatosOrden datos) => s.Pedir("POST", ruta, equipo, new { aprobar, datos });
        (await Resolver(true, Buena with { TieneFirma = false })).Es(400, "orden_incompleta");
        (await Resolver(false, Buena)).Es(400, "falta_motivo");
        (await Resolver(true, Buena)).Es(200);
        (await Resolver(true, Buena)).Es(409, "orden_resuelta");
        Assert.Contains("Aprobamos tu orden", (string)(await s.Pedir("GET", "/mensajes", marta)).Datos!.AsArray().Last()!["texto"]!);

        // Respuestas fuera de formato: el trámite sigue, con carga manual.
        var otroEstudio = Json.Escribir(Buena).Replace("ecografia_abdominal", "cirugia");
        foreach (var mala in new[] { "APROBADA", otroEstudio, "{}", "" })
        {
            lector.Respuesta = mala;
            var r = await Subir(Jpg);
            r.Es(201);
            Assert.Equal((false, "en_revision"), ((bool)r.Datos!["leidaPorIA"]!, (string)r.Datos["estado"]!));
        }
        (await Subir(Encoding.UTF8.GetBytes("<svg onload=\"alert(1)\"/>"))).Es(400, "imagen_invalida");
        (await Subir([.. Jpg, .. new byte[1_400_000]])).Es(201); // una foto grande entra
        (await Subir([.. Jpg, .. new byte[2_000_000]])).Es(413, "muy_grande");
    }
}
