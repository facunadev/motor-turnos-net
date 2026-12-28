namespace MotorTurnos;

public sealed class Reservas(Contexto ctx, Mensajeria mensajeria)
{
    private sealed class CupoBloqueado : FilaCupo
    {
        public DateTime? OfrecidoHasta { get; init; }
        public bool Activo { get; init; }
    }

    private sealed class Tramo
    {
        public DateTime Inicio { get; init; }
        public DateTime Fin { get; init; }
    }

    /// <summary>
    /// Reserva dentro de una transacción ya abierta.
    /// Orden de bloqueo: primero la persona, después el cupo. Respetarlo siempre evita
    /// que dos operaciones se esperen mutuamente (deadlock). "no key update" excluye a
    /// otras reservas, pero deja insertar avisos que apuntan a la misma fila.
    /// </summary>
    internal async Task<int> ReservarEnTransaccionAsync(IConsulta q, int personaId, int cupoId, Origen origen)
    {
        var config = ctx.Config;
        var t = ctx.Ahora;

        var activa = await q.PrimeroAsync<bool?>(
            "select activa from turnos.personas where id = @personaId and negocio_id = @negocio for no key update",
            new { personaId, negocio = config.Id });
        if (activa is null) throw new ErrorTurnos("persona_inexistente", "No encontramos tu cuenta.", 404);
        if (activa is false) throw new ErrorTurnos("cuenta_inactiva", Personas.CuentaInactiva, 403);

        // "for share" del recurso: una baja simultánea espera a esta reserva, o esta reserva ve la baja.
        var cupo = await q.PrimeroAsync<CupoBloqueado>(
            $"""
            select {FilaCupo.Columnas}, c.ofrecido_hasta, rec.activo from turnos.cupos c {FilaCupo.UnirRecurso}
            where c.id = @cupoId and c.negocio_id = @negocio for no key update of c for share of rec
            """, new { cupoId, negocio = config.Id })
            ?? throw new ErrorTurnos("cupo_inexistente", "Ese horario no existe.", 404);
        if (!cupo.Activo) throw new ErrorTurnos("recurso_inactivo", "Ese horario ya no está disponible. Elegí otro.", 410);
        if (cupo.Inicio <= t.AddMinutes(config.Reglas.AnticipacionMinimaMin))
        {
            throw new ErrorTurnos("cupo_vencido", "Ese horario ya no se puede reservar. Elegí uno más adelante.", 410);
        }
        if (origen != Origen.ListaEspera && cupo.OfrecidoHasta > t)
        {
            throw new ErrorTurnos("cupo_ofrecido", "Ese horario se le está ofreciendo a la lista de espera. Probá con otro.");
        }
        if (await q.PrimeroAsync<bool>("select true from turnos.reservas where cupo_id = @cupoId and estado <> 'cancelada'", new { cupoId }))
        {
            throw new ErrorTurnos("cupo_ocupado", "Alguien reservó ese horario recién. Elegí otro.");
        }

        var activas = await q.ListarAsync<Tramo>(
            """
            select c.inicio, c.fin from turnos.reservas r join turnos.cupos c on c.id = r.cupo_id
            where r.persona_id = @personaId and r.estado <> 'cancelada' and c.fin > @t
            """, new { personaId, t });
        if (activas.Count >= config.Reglas.MaxReservasActivas)
        {
            throw new ErrorTurnos("demasiadas_reservas", $"Podés tener hasta {config.Reglas.MaxReservasActivas} turnos a la vez. Cancelá uno para sacar otro.");
        }
        if (activas.Any(a => a.Inicio < cupo.Fin && a.Fin > cupo.Inicio))
        {
            throw new ErrorTurnos("superpuesta", "Ya tenés otro turno en ese horario.");
        }

        var id = await q.PrimeroAsync<int>(
            "insert into turnos.reservas (negocio_id, cupo_id, persona_id, origen) values (@negocio, @cupoId, @personaId, @origen) returning id",
            new { negocio = config.Id, cupoId, personaId, origen = origen.Texto() });
        await mensajeria.EncolarAsync(q, personaId,
            $"Turno confirmado: {config.NombreServicio(cupo.ServicioId)} con {cupo.Recurso}, {ctx.Legible(cupo.Inicio)}. {cupo.Lugar}.");
        return id;
    }

    public async Task<Reserva> ReservarAsync(int personaId, int cupoId, Origen origen = Origen.Web)
    {
        var id = await ctx.Db.TransaccionAsync(q => ReservarEnTransaccionAsync(q, personaId, cupoId, origen));
        await mensajeria.DespacharAsync();
        return (await DePersonaAsync(personaId)).Single(r => r.ReservaId == id);
    }

    private sealed class FilaReserva : FilaCupo
    {
        public int ReservaId { get; init; }
        public string Origen { get; init; } = "";
        public string Estado { get; init; } = "";
    }

    /// <summary>Los turnos próximos de una persona, confirmados o suspendidos.</summary>
    public async Task<List<Reserva>> DePersonaAsync(int personaId)
    {
        var t = ctx.Ahora;
        var limite = TimeSpan.FromHours(ctx.Config.Reglas.HorasMinimasCancelacion);
        var filas = await ctx.Db.ListarAsync<FilaReserva>(
            $"""
            select r.id as reserva_id, r.origen, r.estado, {FilaCupo.Columnas}
            from turnos.reservas r join turnos.cupos c on c.id = r.cupo_id {FilaCupo.UnirRecurso}
            where r.negocio_id = @negocio and r.persona_id = @personaId and r.estado <> 'cancelada' and c.fin > @t
            order by c.inicio
            """, new { negocio = ctx.Config.Id, personaId, t });
        return filas.ConvertAll(f => new Reserva(
            f.Id, f.ServicioId, ctx.Config.NombreServicio(f.ServicioId), f.Recurso, f.Lugar, f.Inicio, f.Fin,
            f.ReservaId, Enums.Leer<EstadoReserva>(f.Estado), Enums.Leer<Origen>(f.Origen), f.Inicio - t >= limite));
    }
}
