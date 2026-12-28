namespace MotorTurnos;

/// <param name="Desde">Fecha local, inclusive.</param>
/// <param name="Hasta">Fecha local, inclusive.</param>
public sealed record FiltroCupos(
    string ServicioId, DateOnly? Desde = null, DateOnly? Hasta = null, Franja Franja = Franja.Cualquiera, int Limite = 200);

public sealed class Agenda(Contexto ctx)
{
    private sealed class FilaRecurso
    {
        public string Id { get; init; } = "";
        public string ServicioId { get; init; } = "";
        public string Agenda { get; init; } = "";
    }

    /// <summary>
    /// Crea los cupos de los próximos días según la agenda de cada recurso.
    /// Se puede llamar muchas veces: los que ya existen no se tocan.
    /// </summary>
    public async Task GenerarAsync()
    {
        var config = ctx.Config;
        await ctx.Db.EjecutarAsync(
            """
            insert into turnos.recursos (negocio_id, id, nombre, servicio_id, lugar, agenda)
            select @negocio, r.id, r.nombre, r."servicioId", r.lugar, r.agenda
            from jsonb_to_recordset(@recursos::jsonb) as r(id text, nombre text, "servicioId" text, lugar text, agenda jsonb)
            on conflict do nothing
            """, new { negocio = config.Id, recursos = Json.Escribir(config.Recursos) });

        var recursos = await ctx.Db.ListarAsync<FilaRecurso>(
            "select id, servicio_id, agenda from turnos.recursos where negocio_id = @negocio and activo", new { negocio = config.Id });
        var cupos = recursos.SelectMany(r => CuposDe(r.Id, r.ServicioId, Json.Leer<List<Bloque>>(r.Agenda)));

        await ctx.Db.EjecutarAsync(
            """
            insert into turnos.cupos (negocio_id, servicio_id, recurso_id, inicio, fin)
            select @negocio, f.servicio, f.recurso, f.inicio, f.fin
            from jsonb_to_recordset(@cupos::jsonb) as f(servicio text, recurso text, inicio timestamptz, fin timestamptz)
            on conflict do nothing
            """, new { negocio = config.Id, cupos = Json.Escribir(cupos) });
    }

    private sealed record NuevoCupo(string Servicio, string Recurso, DateTime Inicio, DateTime Fin);

    private IEnumerable<NuevoCupo> CuposDe(string recursoId, string servicioId, List<Bloque> agenda)
    {
        var config = ctx.Config;
        var servicio = config.Servicios.FirstOrDefault(s => s.Id == servicioId)
            ?? throw new InvalidOperationException($"El recurso {recursoId} apunta a un servicio inexistente");
        for (var i = 0; i <= config.Reglas.DiasVisibles; i++)
        {
            var fecha = ctx.Hoy.AddDays(i);
            foreach (var bloque in agenda.Where(b => b.Dias.Contains((int)fecha.DayOfWeek)))
            {
                var cierre = Fechas.AInstante(fecha, bloque.Hasta, config.ZonaHoraria);
                var inicio = Fechas.AInstante(fecha, bloque.Desde, config.ZonaHoraria);
                for (var fin = inicio.AddMinutes(servicio.DuracionMin); fin <= cierre; fin = inicio.AddMinutes(servicio.DuracionMin))
                {
                    yield return new(servicio.Id, recursoId, inicio, fin);
                    inicio = fin;
                }
            }
        }
    }

    public async Task<List<Cupo>> BuscarAsync(FiltroCupos filtro)
    {
        var config = ctx.Config;
        config.ExigirServicio(filtro.ServicioId);
        var t = ctx.Ahora;
        var filas = await ctx.Db.ListarAsync<FilaCupo>(
            $"""
            select {FilaCupo.Columnas} from turnos.cupos c {FilaCupo.UnirRecurso}
            where rec.activo and c.negocio_id = @negocio and c.servicio_id = @servicio
              and c.inicio > @primero
              and (c.ofrecido_hasta is null or c.ofrecido_hasta <= @t)
              and not exists (select 1 from turnos.reservas r where r.cupo_id = c.id and r.estado <> 'cancelada')
              and (@desde::date is null or (c.inicio at time zone @zona)::date >= @desde::date)
              and (@hasta::date is null or (c.inicio at time zone @zona)::date <= @hasta::date)
              and (@franja = 'cualquiera' or (@franja = 'manana') = (extract(hour from c.inicio at time zone @zona) < 13))
            order by c.inicio, c.id
            limit @limite
            """,
            new
            {
                negocio = config.Id,
                servicio = filtro.ServicioId,
                primero = t.AddMinutes(config.Reglas.AnticipacionMinimaMin),
                t,
                desde = filtro.Desde?.ToString("yyyy-MM-dd"),
                hasta = filtro.Hasta?.ToString("yyyy-MM-dd"),
                franja = filtro.Franja.Texto(),
                zona = config.ZonaHoraria,
                limite = filtro.Limite,
            });
        return filas.ConvertAll(f => f.ACupo(config));
    }
}
