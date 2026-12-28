namespace MotorTurnos;

public sealed class ListaEspera(Contexto ctx, Mensajeria mensajeria, Reservas reservas)
{
    /// <param name="q">Para anotarla dentro de una transacción ya abierta.</param>
    public Task AnotarseAsync(int personaId, string servicioId, Franja franja, IConsulta? q = null)
    {
        ctx.Config.ExigirServicio(servicioId);
        return (q ?? ctx.Db).EjecutarAsync(
            """
            insert into turnos.espera (negocio_id, persona_id, servicio_id, franja) values (@negocio, @personaId, @servicioId, @franja)
            on conflict (persona_id, servicio_id) where estado = 'activa' do update set franja = excluded.franja
            """, new { negocio = ctx.Config.Id, personaId, servicioId, franja = franja.Texto() });
    }

    public Task SalirAsync(int personaId, int esperaId) => ctx.Db.EjecutarAsync(
        """
        update turnos.espera set estado = 'cancelada'
        where id = @esperaId and persona_id = @personaId and negocio_id = @negocio and estado = 'activa'
        """, new { esperaId, personaId, negocio = ctx.Config.Id });

    private sealed class FilaEspera
    {
        public int Id { get; init; }
        public int PersonaId { get; init; }
        public string ServicioId { get; init; } = "";
        public string Franja { get; init; } = "";
        public DateTime Creada { get; init; }
    }

    public async Task<List<Espera>> DePersonaAsync(int personaId)
    {
        var filas = await ctx.Db.ListarAsync<FilaEspera>(
            """
            select id, servicio_id, franja, creada from turnos.espera
            where negocio_id = @negocio and persona_id = @personaId and estado = 'activa' order by id
            """, new { negocio = ctx.Config.Id, personaId });
        return filas.ConvertAll(f => new Espera(
            f.Id, f.ServicioId, ctx.Config.NombreServicio(f.ServicioId), Enums.Leer<Franja>(f.Franja), f.Creada));
    }

    /// <summary>
    /// Aparta el cupo recién liberado y avisa a los primeros de la lista.
    /// El primero que confirma se lo queda. Si nadie confirma, vuelve solo a la agenda.
    /// </summary>
    internal async Task<int> OfrecerCupoAsync(IConsulta q, FilaCupo cupo, int exceptoPersonaId)
    {
        var config = ctx.Config;
        var t = ctx.Ahora;
        var limite = cupo.Inicio.AddMinutes(-config.Reglas.AnticipacionMinimaMin);
        var vence = t.AddMinutes(config.Reglas.Oferta.MinutosVigencia);
        if (vence > limite) vence = limite;
        if (vence <= t) return 0;
        var atiende = await q.PrimeroAsync<bool>(
            $"select rec.activo from turnos.cupos c {FilaCupo.UnirRecurso} where c.id = @id", new { id = cupo.Id });
        if (!atiende) return 0;

        var interesados = await q.ListarAsync<FilaEspera>(
            """
            select e.id, e.persona_id from turnos.espera e join turnos.personas p on p.id = e.persona_id and p.activa
            where e.negocio_id = @negocio and e.servicio_id = @servicio and e.estado = 'activa' and e.persona_id <> @excepto
              and (e.franja = 'cualquiera' or (e.franja = 'manana') = (extract(hour from @inicio::timestamptz at time zone @zona) < 13))
            order by e.creada, e.id limit @maximo
            """,
            new
            {
                negocio = config.Id,
                servicio = cupo.ServicioId,
                excepto = exceptoPersonaId,
                inicio = cupo.Inicio,
                zona = config.ZonaHoraria,
                maximo = config.Reglas.Oferta.MaxAvisos,
            });
        if (interesados.Count == 0) return 0;

        await q.EjecutarAsync("update turnos.cupos set ofrecido_hasta = @vence where id = @id", new { id = cupo.Id, vence });
        foreach (var i in interesados)
        {
            var oferta = await q.PrimeroAsync<int>(
                """
                insert into turnos.ofertas (negocio_id, cupo_id, espera_id, persona_id, vence)
                values (@negocio, @cupo, @espera, @persona, @vence) returning id
                """, new { negocio = config.Id, cupo = cupo.Id, espera = i.Id, persona = i.PersonaId, vence });
            var token = Firma.Firmar("oferta", "oferta", oferta, vence, ctx.Secreto);
            await mensajeria.EncolarAsync(q, i.PersonaId,
                $"Se liberó un turno de {config.NombreServicio(cupo.ServicioId)} con {cupo.Recurso}: {ctx.Legible(cupo.Inicio)}. "
                + $"Es para quien confirme primero, hasta las {Fechas.HoraLegible(vence, config.ZonaHoraria)}.",
                $"{ctx.UrlBase}/oferta/{token}");
        }
        return interesados.Count;
    }

    private sealed class FilaOferta
    {
        public int Id { get; init; }
        public int CupoId { get; init; }
        public int EsperaId { get; init; }
        public int PersonaId { get; init; }
        public string Estado { get; init; } = "";
        public DateTime Vence { get; init; }
    }

    private async Task<(FilaOferta Oferta, EstadoOferta Estado)> LeerOfertaAsync(IConsulta q, string token)
    {
        var invalido = new ErrorTurnos("enlace_invalido", "El enlace no es válido.", 404);
        var v = Firma.Verificar("oferta", token, ctx.Secreto, ctx.Ahora) ?? throw invalido;
        var oferta = await q.PrimeroAsync<FilaOferta>(
            "select id, cupo_id, espera_id, persona_id, estado, vence from turnos.ofertas where id = @id and negocio_id = @negocio",
            new { id = (int)v.Datos["oferta"]!, negocio = ctx.Config.Id }) ?? throw invalido;
        var estado = oferta.Estado switch
        {
            "aceptada" => EstadoOferta.Aceptada,
            "perdida" => EstadoOferta.Perdida,
            _ => v.Vencido ? EstadoOferta.Vencida : EstadoOferta.Disponible,
        };
        return (oferta, estado);
    }

    private async Task<Cupo> LeerCupoAsync(int id) => (await ctx.Db.PrimeroAsync<FilaCupo>(
        $"select {FilaCupo.Columnas} from turnos.cupos c {FilaCupo.UnirRecurso} where c.id = @id", new { id }))!.ACupo(ctx.Config);

    /// <summary>Solo mira. Las vistas previas de los mensajeros abren enlaces solas y no deben tomar el turno.</summary>
    public async Task<VistaOferta> VerOfertaAsync(string token)
    {
        var (oferta, estado) = await LeerOfertaAsync(ctx.Db, token);
        return new(await LeerCupoAsync(oferta.CupoId), oferta.Vence, estado);
    }

    public async Task<Cupo> AceptarOfertaAsync(string token)
    {
        var cupoId = await ctx.Db.TransaccionAsync(async q =>
        {
            var (previa, _) = await LeerOfertaAsync(q, token);
            // Bloquear el cupo ordena a los que confirman a la vez: pasan de a uno.
            // Primero la persona, igual que en ReservarEnTransaccionAsync.
            await q.EjecutarAsync("select 1 from turnos.personas where id = @id for no key update", new { id = previa.PersonaId });
            await q.EjecutarAsync("select 1 from turnos.cupos where id = @id for no key update", new { id = previa.CupoId });
            var (oferta, estado) = await LeerOfertaAsync(q, token);
            switch (estado)
            {
                case EstadoOferta.Aceptada:
                    return oferta.CupoId;
                case EstadoOferta.Perdida:
                    throw new ErrorTurnos("oferta_perdida", "Otra persona confirmó primero. Seguís en la lista de espera.");
                case EstadoOferta.Vencida:
                    throw new ErrorTurnos("oferta_vencida", "El plazo para confirmar terminó. Seguís en la lista de espera.", 410);
            }

            await reservas.ReservarEnTransaccionAsync(q, oferta.PersonaId, oferta.CupoId, Origen.ListaEspera);
            await q.EjecutarAsync("update turnos.cupos set ofrecido_hasta = null where id = @id", new { id = oferta.CupoId });
            await q.EjecutarAsync(
                """
                update turnos.ofertas set estado = case when id = @id then 'aceptada' else 'perdida' end
                where cupo_id = @cupo and estado = 'pendiente'
                """, new { id = oferta.Id, cupo = oferta.CupoId });
            await q.EjecutarAsync("update turnos.espera set estado = 'atendida' where id = @id", new { id = oferta.EsperaId });
            return oferta.CupoId;
        });
        await mensajeria.DespacharAsync();
        return await LeerCupoAsync(cupoId);
    }
}
