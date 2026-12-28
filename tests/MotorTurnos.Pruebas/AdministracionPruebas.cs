using static MotorTurnos.Pruebas.Escenario;

namespace MotorTurnos.Pruebas;

public class AdministracionPruebas
{
    private static async Task<EstadoReserva[]> Estados(Escenario e, int persona) =>
        [.. (await e.Motor.Reservas.DePersonaAsync(persona)).Select(r => r.Estado)];

    [Fact]
    public async Task LaBajaDeUnaPersonaAvisaSiTieneTurnosLosSuspendeYAlReactivarlaVuelven()
    {
        await using var e = await CrearAsync();
        var (admin, reservas) = (e.Motor.Administracion, e.Motor.Reservas);
        var (ana, beto, caro) = (e.Personas[0], e.Personas[1], e.Personas[2]);
        var cupos = await e.Padel("2027-01-05");
        var (martes, miercoles) = (cupos[0], cupos[3]);
        await reservas.ReservarAsync(ana, martes.Id);
        await reservas.ReservarAsync(ana, miercoles.Id);
        await e.Motor.Espera.AnotarseAsync(caro, "padel", Franja.Cualquiera);

        var aviso = await Falla("tiene_turnos", admin.DesactivarUsuarioAsync(ana, confirmar: false));
        Assert.Matches(@"2 turnos próximos: martes 5 de enero, .* \(Cancha 1\); miércoles", aviso.Message);
        Assert.Equal([EstadoReserva.Confirmada, EstadoReserva.Confirmada], await Estados(e, ana)); // sin confirmar no cambia nada

        Assert.Equal(2, await admin.DesactivarUsuarioAsync(ana, confirmar: true));
        Assert.Equal([EstadoReserva.Suspendida, EstadoReserva.Suspendida], await Estados(e, ana));
        Assert.Null(await e.Motor.Personas.BuscarAsync(ana)); // corta la sesión abierta
        await Falla("cuenta_inactiva", e.Motor.Personas.IngresarAsync("1", "1234"));
        await Falla("ingreso_invalido", e.Motor.Personas.IngresarAsync("1", "0000")); // sin el PIN no revela la baja
        await Falla("cupo_ocupado", reservas.ReservarAsync(beto, martes.Id)); // conserva el lugar
        Assert.DoesNotContain(await e.Padel(), c => c.Id == martes.Id);
        Assert.Equal("", await e.UltimoMensaje(caro)); // no se ofrece a la lista de espera

        e.Reloj.Hora = new(2027, 1, 5, 18, 0, 0, DateTimeKind.Utc); // el turno del martes ya pasó
        Assert.Equal(1, await admin.ReactivarUsuarioAsync(ana));
        Assert.Equal([EstadoReserva.Confirmada], await Estados(e, ana));
    }

    [Fact]
    public async Task LaBajaDeQuienAtiendeSuspendeSusTurnosAvisaYRetiraSusHorarios()
    {
        await using var e = await CrearAsync();
        var (admin, reservas) = (e.Motor.Administracion, e.Motor.Reservas);
        var (ana, beto) = (e.Personas[0], e.Personas[1]);
        var cupos = await e.Padel("2027-01-06");
        await reservas.ReservarAsync(ana, cupos[0].Id);
        var deBeto = await reservas.ReservarAsync(beto, cupos[1].Id);
        await Falla("tiene_turnos", admin.DesactivarRecursoAsync("p1", confirmar: false));
        Assert.Equal(2, await admin.DesactivarRecursoAsync("p1", confirmar: true));
        Assert.Contains("Cancha 1 no atiende por ahora", await e.UltimoMensaje(ana));
        Assert.Empty(await e.Padel());
        await Falla("recurso_inactivo", reservas.ReservarAsync(ana, cupos[2].Id));
        await e.Motor.Agenda.GenerarAsync(); // la carga inicial no lo vuelve a activar
        Assert.Empty(await e.Padel());

        await e.Motor.Cancelaciones.CancelarAsync(deBeto.ReservaId, beto); // puede soltar un turno suspendido
        // Con las dos partes de baja, el turno vuelve recién cuando están las dos.
        Assert.Equal(0, await admin.DesactivarUsuarioAsync(ana, confirmar: false));
        Assert.Equal(0, await admin.ReactivarRecursoAsync("p1"));
        Assert.Equal(1, await admin.ReactivarUsuarioAsync(ana));
        Assert.Equal([EstadoReserva.Confirmada], await Estados(e, ana));
        Assert.Contains(await e.Padel(), c => c.Id == cupos[1].Id);
    }

    [Fact]
    public async Task UnaBajaYReservasSimultaneasNoDejanTurnosConfirmadosSinQuienAtienda()
    {
        await using var e = await CrearAsync();
        var cupos = await e.Padel("2027-01-06");
        Task Reservar(int i) => e.Motor.Reservas.ReservarAsync(e.Personas[i], cupos[i].Id);
        await TodasAsync([Reservar(0), Reservar(1), e.Motor.Administracion.DesactivarRecursoAsync("p1", confirmar: true), Reservar(2), Reservar(3)]);
        Assert.False((await e.Motor.Administracion.ListarRecursosAsync()).Single(r => r.Id == "p1").Activo);
        foreach (var p in e.Personas) Assert.All(await Estados(e, p), x => Assert.Equal(EstadoReserva.Suspendida, x));
    }

    [Fact]
    public async Task AltaYModificacionDeUsuarios()
    {
        await using var e = await CrearAsync();
        var (admin, personas) = (e.Motor.Administracion, e.Motor.Personas);
        await Falla("documento_repetido", personas.CrearAsync(new("1", "Repetida", "1234")));
        var nueva = await personas.CrearAsync(new("55", "Nueva", "1234"));
        await admin.EditarUsuarioAsync(nueva.Id, "Eva", Rol.Cliente);
        Assert.Equal("Eva", (await personas.IngresarAsync("55", "1234")).Nombre); // sin PIN nuevo, sigue el anterior
        var r = await e.Motor.Reservas.ReservarAsync(nueva.Id, (await e.Padel())[0].Id);
        await Falla("tiene_turnos", admin.EditarUsuarioAsync(nueva.Id, "Eva", Rol.Equipo));
        await e.Motor.Cancelaciones.CancelarAsync(r.ReservaId, personaId: null);
        await admin.EditarUsuarioAsync(nueva.Id, "Eva", Rol.Equipo, "9876");
        Assert.Equal(Rol.Equipo, (await personas.IngresarAsync("55", "9876")).Rol);
        Assert.Equal(5, (await admin.ListarUsuariosAsync()).Count);
        await Falla("usuario_inexistente", admin.EditarUsuarioAsync(999, "Nadie", Rol.Cliente));
    }

    [Fact]
    public async Task AltaYModificacionDeQuienAtiende()
    {
        await using var e = await CrearAsync();
        var admin = e.Motor.Administracion;
        await Falla("horario_invalido", admin.CrearRecursoAsync("Cancha 3", "padel", "Sede Sur", [new([6], "10:00", "10:30")]));
        await Falla("horario_invalido", admin.CrearRecursoAsync("Cancha 3", "padel", "Sede Sur", [new([6], "12:00", "10:00")]));
        var id = await admin.CrearRecursoAsync("Cancha 3", "padel", "Sede Sur", [new([6], "10:00", "12:00")]);
        Assert.Equal(["Cancha 3", "Cancha 3"], (await e.Padel("2027-01-09", "2027-01-09")).Select(c => c.Recurso));
        await admin.EditarRecursoAsync(id, "Cancha techada", "Sede Sur");
        Assert.Equal("Cancha techada", (await e.Padel("2027-01-09", "2027-01-09"))[0].Recurso);
    }
}
