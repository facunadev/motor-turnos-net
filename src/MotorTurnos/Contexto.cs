using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace MotorTurnos;

/// <summary>Lo que necesita cada parte del motor para trabajar.</summary>
public sealed record Contexto
{
    public required ConfigNegocio Config { get; init; }
    public required BaseDatos Db { get; init; }
    /// <summary>Clave para firmar los enlaces de la lista de espera.</summary>
    public required string Secreto { get; init; }
    /// <summary>Dirección pública de la app, para armar enlaces.</summary>
    public required string UrlBase { get; init; }
    public ICanal Canal { get; init; } = new CanalSimulado();
    public TimeProvider Reloj { get; init; } = TimeProvider.System;
    public ILogger Log { get; init; } = NullLogger.Instance;

    public DateTime Ahora => Reloj.GetUtcNow().UtcDateTime;
    public DateOnly Hoy => Fechas.Local(Ahora, Config.ZonaHoraria);
    public string Legible(DateTime instante) => Fechas.Legible(instante, Config.ZonaHoraria);
}

/// <summary>Un cupo tal como sale de la base. Se arma con <see cref="Columnas"/> y <see cref="UnirRecurso"/>.</summary>
public class FilaCupo
{
    /// <summary>Columnas y unión que arman una fila a partir de turnos.cupos c.</summary>
    public const string Columnas = "c.id, c.servicio_id, c.inicio, c.fin, rec.nombre as recurso, rec.lugar";
    public const string UnirRecurso = "join turnos.recursos rec on rec.negocio_id = c.negocio_id and rec.id = c.recurso_id";

    public int Id { get; init; }
    public string ServicioId { get; init; } = "";
    public string Recurso { get; init; } = "";
    public string Lugar { get; init; } = "";
    public DateTime Inicio { get; init; }
    public DateTime Fin { get; init; }

    public Cupo ACupo(ConfigNegocio config) =>
        new(Id, ServicioId, config.NombreServicio(ServicioId), Recurso, Lugar, Inicio, Fin);
}
