using System.Buffers.Text;
using System.Text;
using System.Text.Json.Nodes;
using static MotorTurnos.Pruebas.Escenario;

namespace MotorTurnos.Pruebas;

public class AgendaPruebas
{
    [Fact]
    public async Task ArmaLosHorariosEnHoraLocalYRespetaLaAnticipacionMinima()
    {
        await using var e = await CrearAsync();
        var cupos = await e.Padel(hasta: "2027-01-04");
        // Son las 08:30 y hace falta 1 hora: el de las 09:00 ya no se ofrece.
        Assert.Equal(
            ["lunes 4 de enero, 10:00", "lunes 4 de enero, 11:00", "lunes 4 de enero, 18:00", "lunes 4 de enero, 19:00"],
            cupos.Select(c => Fechas.Legible(c.Inicio, Cancha.ZonaHoraria)));
        Assert.Equal(2, (await e.Padel(hasta: "2027-01-04", franja: Franja.Tarde)).Count);
    }

    [Fact]
    public async Task GenerarlaOtraVezNoDuplicaNada()
    {
        await using var e = await CrearAsync();
        var antes = await e.Padel();
        await e.Motor.Agenda.GenerarAsync();
        Assert.Equal(antes, await e.Padel());
        await Falla("servicio_inexistente", e.Motor.Agenda.BuscarAsync(new("tenis")));
    }

    [Fact]
    public void RespetaElCambioDeHorario()
    {
        // Nueva York adelanta el reloj el 14 de marzo de 2027: las 9 pasan de ser las 14 UTC a las 13.
        const string zona = "America/New_York";
        Assert.Equal(14, Fechas.AInstante(new(2027, 3, 13), "09:00", zona).Hour);
        Assert.Equal(13, Fechas.AInstante(new(2027, 3, 14), "09:00", zona).Hour);
        // Las 02:30 de ese día no existen: se toma un instante válido en lugar de fallar.
        Assert.Equal(DateTimeKind.Utc, Fechas.AInstante(new(2027, 3, 14), "02:30", zona).Kind);
    }
}

public class ReservasPruebas
{
    [Fact]
    public async Task SiMuchosPidenElMismoCupoALaVezUnoSoloLoConsigue()
    {
        await using var e = await CrearAsync();
        var cupo = (await e.Padel("2027-01-06"))[0];
        var r = await TodasAsync(e.Personas.Select(p => e.Motor.Reservas.ReservarAsync(p, cupo.Id)));
        Assert.Single(r, x => x is null);
        Assert.All(r.OfType<ErrorTurnos>(), x => Assert.Equal("cupo_ocupado", x.Codigo));
    }

    [Fact]
    public async Task NoPermiteDosTurnosSuperpuestosNiPasarseDelMaximo()
    {
        await using var e = await CrearAsync();
        var (ana, reservas) = (e.Personas[0], e.Motor.Reservas);
        var padel = await e.Padel("2027-01-06");
        var futbol = await e.Motor.Agenda.BuscarAsync(new("futbol", new(2027, 1, 6)));
        await reservas.ReservarAsync(ana, padel[0].Id); // 09:00 a 10:00
        await Falla("superpuesta", reservas.ReservarAsync(ana, futbol[0].Id)); // 09:30
        await reservas.ReservarAsync(ana, padel[1].Id);
        await reservas.ReservarAsync(ana, padel[2].Id);
        await Falla("demasiadas_reservas", reservas.ReservarAsync(ana, padel[3].Id));
    }

    [Fact]
    public async Task NoDejaCancelarTurnosAjenosNiFueraDeTerminoSalvoAlEquipo()
    {
        await using var e = await CrearAsync();
        var (ana, beto, cancelar) = (e.Personas[0], e.Personas[1], e.Motor.Cancelaciones);
        var hoy = await e.Motor.Reservas.ReservarAsync(ana, (await e.Padel())[0].Id);
        Assert.False(hoy.Cancelable);
        await Falla("reserva_inexistente", cancelar.CancelarAsync(hoy.ReservaId, beto));
        await Falla("cancelacion_tardia", cancelar.CancelarAsync(hoy.ReservaId, ana));
        await cancelar.CancelarAsync(hoy.ReservaId, personaId: null);
        await Falla("ya_cancelada", cancelar.CancelarAsync(hoy.ReservaId, personaId: null));
        Assert.Empty(await e.Motor.Reservas.DePersonaAsync(ana));
    }
}

public class ListaEsperaPruebas
{
    private static async Task<(Cupo Cupo, int Avisados)> Liberar(Escenario e)
    {
        var cupo = (await e.Padel("2027-01-06"))[0];
        var r = await e.Motor.Reservas.ReservarAsync(e.Personas[0], cupo.Id);
        foreach (var p in e.Personas.Skip(1)) await e.Motor.Espera.AnotarseAsync(p, "padel", Franja.Cualquiera);
        return (cupo, await e.Motor.Cancelaciones.CancelarAsync(r.ReservaId, e.Personas[0]));
    }

    private static async Task<string> UltimaOferta(Escenario e, int persona) =>
        (await e.Motor.Mensajeria.BandejaAsync(persona)).Last(m => m.Enlace is not null).Enlace!.Split("/oferta/")[1];

    [Fact]
    public async Task AvisaALosQueEsperanYSeQuedaConElTurnoElPrimeroQueConfirma()
    {
        await using var e = await CrearAsync();
        var (cupo, avisados) = await Liberar(e);
        Assert.Equal(3, avisados);
        // Mientras se ofrece, no aparece en la agenda ni se puede reservar por afuera.
        Assert.DoesNotContain(await e.Padel(), c => c.Id == cupo.Id);
        await Falla("cupo_ofrecido", e.Motor.Reservas.ReservarAsync(e.Personas[0], cupo.Id));

        var otros = e.Personas.Skip(1).ToArray();
        var tokens = await Task.WhenAll(otros.Select(p => UltimaOferta(e, p)));
        var r = await TodasAsync(tokens.Select(t => e.Motor.Espera.AceptarOfertaAsync(t)));
        Assert.Single(r, x => x is null);
        Assert.All(r.OfType<ErrorTurnos>(), x => Assert.Equal("oferta_perdida", x.Codigo));

        var ganador = Array.IndexOf(r, null);
        Assert.Equal(Origen.ListaEspera, Assert.Single(await e.Motor.Reservas.DePersonaAsync(otros[ganador])).Origen);
        Assert.Empty(await e.Motor.Espera.DePersonaAsync(otros[ganador]));
        Assert.Single(await e.Motor.Espera.DePersonaAsync(otros[(ganador + 1) % 3]));
        // Confirmar dos veces el mismo enlace no reserva de nuevo.
        Assert.Equal(cupo.Id, (await e.Motor.Espera.AceptarOfertaAsync(tokens[ganador])).Id);
        Assert.Single(await e.Motor.Reservas.DePersonaAsync(otros[ganador]));
    }

    [Fact]
    public async Task SiNadieConfirmaATiempoElCupoVuelveALaAgenda()
    {
        await using var e = await CrearAsync();
        var (cupo, _) = await Liberar(e);
        var token = await UltimaOferta(e, e.Personas[1]);
        Assert.Equal(EstadoOferta.Disponible, (await e.Motor.Espera.VerOfertaAsync(token)).Estado);
        e.Reloj.Hora = Lunes.AddMinutes(21);
        Assert.Equal(EstadoOferta.Vencida, (await e.Motor.Espera.VerOfertaAsync(token)).Estado);
        await Falla("oferta_vencida", e.Motor.Espera.AceptarOfertaAsync(token));
        Assert.Contains(await e.Padel(), c => c.Id == cupo.Id);
    }

    [Fact]
    public async Task RechazaEnlacesAlterados()
    {
        await using var e = await CrearAsync();
        await Liberar(e);
        var partes = (await UltimaOferta(e, e.Personas[1])).Split('.');
        var datos = JsonNode.Parse(Base64Url.DecodeFromChars(partes[0]))!;
        datos["oferta"] = (int)datos["oferta"]! + 1;
        var falso = Base64Url.EncodeToString(Encoding.UTF8.GetBytes(datos.ToJsonString()));
        await Falla("enlace_invalido", e.Motor.Espera.AceptarOfertaAsync($"{falso}.{partes[1]}"));
        await Falla("enlace_invalido", e.Motor.Espera.AceptarOfertaAsync("cualquier-cosa"));
        // Una firma válida pero hecha para otro uso tampoco sirve.
        await Falla("enlace_invalido", e.Motor.Espera.AceptarOfertaAsync(Firma.Firmar("sesion", "oferta", 1, Lunes.AddHours(1), "secreto-de-prueba")));
    }

    [Fact]
    public async Task SoloAvisaAQuienPuedeEnEsaFranja()
    {
        await using var e = await CrearAsync();
        var (ana, beto, caro) = (e.Personas[0], e.Personas[1], e.Personas[2]);
        var r = await e.Motor.Reservas.ReservarAsync(ana, (await e.Padel("2027-01-06", franja: Franja.Manana))[0].Id);
        await e.Motor.Espera.AnotarseAsync(beto, "padel", Franja.Tarde);
        await e.Motor.Espera.AnotarseAsync(caro, "padel", Franja.Manana);
        Assert.Equal(1, await e.Motor.Cancelaciones.CancelarAsync(r.ReservaId, ana));
        Assert.Empty(await e.Motor.Mensajeria.BandejaAsync(beto));
    }
}

public class PersonasPruebas
{
    [Fact]
    public async Task ElIngresoNoDistingueEntreDocumentoInexistenteYPinEquivocado()
    {
        await using var e = await CrearAsync(1);
        Assert.Equal("Persona 1", (await e.Motor.Personas.IngresarAsync("1", "1234")).Nombre);
        var pin = await Falla("ingreso_invalido", e.Motor.Personas.IngresarAsync("1", "0000"));
        var documento = await Falla("ingreso_invalido", e.Motor.Personas.IngresarAsync("999", "1234"));
        Assert.Equal(pin.Message, documento.Message);
    }

    [Fact]
    public void ElPinSeGuardaCifradoYConOtraSalCadaVez()
    {
        var (a, b) = (Pin.Hashear("1234"), Pin.Hashear("1234"));
        Assert.NotEqual(a, b);
        Assert.True(Pin.Correcto("1234", a));
        Assert.False(Pin.Correcto("1235", a));
        Assert.False(Pin.Correcto("1234", "formato:desconocido"));
    }

    [Fact]
    public async Task ElLimiteDePeticionesCortaYSeRenueva()
    {
        await using var e = await CrearAsync(0);
        for (var i = 0; i < 3; i++) await e.Motor.Limites.ControlarAsync("ip:1", 3, 60);
        await Falla("demasiados_pedidos", e.Motor.Limites.ControlarAsync("ip:1", 3, 60));
        await e.Motor.Limites.ControlarAsync("ip:2", 3, 60);
        e.Reloj.Hora = e.Reloj.Hora.AddSeconds(61);
        await e.Motor.Limites.ControlarAsync("ip:1", 3, 60);
    }

    [Theory]
    [InlineData("postgres://ana:c%40ve@servidor:6543/turnos?sslmode=require", "Host=servidor;Port=6543;Database=turnos;Username=ana;Password=c@ve;SSL Mode=Require")]
    [InlineData("postgresql://ana@servidor/turnos", "Host=servidor;Port=5432;Database=turnos;Username=ana")]
    [InlineData("Host=servidor;Database=turnos", "Host=servidor;Database=turnos")]
    public void EntiendeLaDireccionQueEntregaSupabase(string url, string esperada) => Assert.Equal(esperada, BaseDatos.TraducirUrl(url));
}
