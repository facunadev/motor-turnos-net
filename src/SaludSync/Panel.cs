using System.Text.Json.Serialization;
using MotorTurnos;

namespace SaludSync;

public sealed record TurnoEquipo(
    int Id, string ServicioId, string Servicio, string Recurso, string Lugar, DateTime Inicio, DateTime Fin,
    int ReservaId, string Persona, string Origen, string Estado) : Cupo(Id, ServicioId, Servicio, Recurso, Lugar, Inicio, Fin);

public sealed record EsperaEquipo(int Id, string Persona, string Servicio, string Franja, DateTime Creada);

/// <summary>Lo que ve el equipo: turnos, lista de espera y uso de la IA.</summary>
public sealed class Panel(Motor motor)
{
    private Contexto Ctx => motor.Contexto;

    private sealed class FilaTurno : FilaCupo
    {
        public int ReservaId { get; init; }
        public string Persona { get; init; } = "";
        public string Origen { get; init; } = "";
        public string Estado { get; init; } = "";
    }

    public async Task<List<TurnoEquipo>> AgendaAsync()
    {
        var filas = await Ctx.Db.ListarAsync<FilaTurno>(
            $"""
            select r.id as reserva_id, r.origen, r.estado, p.nombre as persona, {FilaCupo.Columnas}
            from turnos.reservas r
            join turnos.cupos c on c.id = r.cupo_id {FilaCupo.UnirRecurso}
            join turnos.personas p on p.id = r.persona_id
            where r.negocio_id = @negocio and r.estado <> 'cancelada' and c.fin > @t
            order by c.inicio limit 200
            """, new { negocio = Ctx.Config.Id, t = Ctx.Ahora });
        return filas.ConvertAll(f => new TurnoEquipo(
            f.Id, f.ServicioId, Ctx.Config.NombreServicio(f.ServicioId), f.Recurso, f.Lugar, f.Inicio, f.Fin,
            f.ReservaId, f.Persona, f.Origen, f.Estado));
    }

    private sealed class FilaEspera
    {
        public int Id { get; init; }
        public string Nombre { get; init; } = "";
        public string ServicioId { get; init; } = "";
        public string Franja { get; init; } = "";
        public DateTime Creada { get; init; }
    }

    public async Task<List<EsperaEquipo>> EsperaAsync()
    {
        var filas = await Ctx.Db.ListarAsync<FilaEspera>(
            """
            select e.id, e.servicio_id, e.franja, e.creada, p.nombre from turnos.espera e
            join turnos.personas p on p.id = e.persona_id
            where e.negocio_id = @negocio and e.estado = 'activa' and p.activa order by e.creada, e.id limit 200
            """, new { negocio = Ctx.Config.Id });
        return filas.ConvertAll(f => new EsperaEquipo(f.Id, f.Nombre, Ctx.Config.NombreServicio(f.ServicioId), f.Franja, f.Creada));
    }

    public sealed class ResumenIA
    {
        public int Llamadas { get; init; }
        public int Errores { get; init; }
        [JsonPropertyName("tokens_entrada")] public long TokensEntrada { get; init; }
        [JsonPropertyName("tokens_salida")] public long TokensSalida { get; init; }
        public int? P50 { get; init; }
        public int? P95 { get; init; }
    }

    public sealed class LlamadaRegistrada
    {
        public int Id { get; init; }
        public string Operacion { get; init; } = "";
        public string Modelo { get; init; } = "";
        public string Estado { get; init; } = "";
        [JsonPropertyName("latencia_ms")] public int LatenciaMs { get; init; }
        [JsonPropertyName("tokens_entrada")] public int TokensEntrada { get; init; }
        [JsonPropertyName("tokens_salida")] public int TokensSalida { get; init; }
        public string? Detalle { get; init; }
        public DateTime Creado { get; init; }
    }

    public sealed record UsoIA(ResumenIA Resumen, List<LlamadaRegistrada> Ultimas);

    /// <summary>
    /// Métricas reales de uso del modelo. No incluye lo que escribieron las personas.
    /// Una llamada detenida no dice cuánto tarda el modelo.
    /// </summary>
    public async Task<UsoIA> IAAsync()
    {
        var resumen = await Ctx.Db.PrimeroAsync<ResumenIA>(
            """
            select count(*)::int as llamadas,
                   (count(*) filter (where estado = 'error'))::int as errores,
                   coalesce(sum(tokens_entrada), 0)::bigint as tokens_entrada,
                   coalesce(sum(tokens_salida), 0)::bigint as tokens_salida,
                   (percentile_cont(0.5) within group (order by latencia_ms) filter (where estado <> 'detenida'))::int as p50,
                   (percentile_cont(0.95) within group (order by latencia_ms) filter (where estado <> 'detenida'))::int as p95
            from turnos.ia_registros where negocio_id = @negocio and creado > @desde
            """, new { negocio = Ctx.Config.Id, desde = Ctx.Ahora.AddDays(-7) });
        var ultimas = await Ctx.Db.ListarAsync<LlamadaRegistrada>(
            """
            select id, operacion, modelo, estado, latencia_ms, tokens_entrada, tokens_salida, detalle, creado
            from turnos.ia_registros where negocio_id = @negocio order by id desc limit 30
            """, new { negocio = Ctx.Config.Id });
        return new(resumen!, ultimas);
    }
}
