using System.Text.RegularExpressions;

namespace MotorTurnos;

/// <summary>Todo lo que cambia de un negocio a otro. El motor no conoce ningún rubro.</summary>
public sealed record ConfigNegocio
{
    public required string Id { get; init; }
    public required string Nombre { get; init; }
    public required string ZonaHoraria { get; init; }
    public required IReadOnlyList<Servicio> Servicios { get; init; }
    /// <summary>Carga inicial. Después se administran en la base, sin publicar de nuevo.</summary>
    public required IReadOnlyList<Recurso> Recursos { get; init; }
    public required Reglas Reglas { get; init; }
    public required IReadOnlyList<Documento> Conocimiento { get; init; }
    public required ConfigAsistente Asistente { get; init; }

    public string NombreServicio(string id) => Servicios.FirstOrDefault(s => s.Id == id)?.Nombre ?? id;

    public Servicio ExigirServicio(string id) => Servicios.FirstOrDefault(s => s.Id == id)
        ?? throw new ErrorTurnos("servicio_inexistente", "No encontramos ese servicio.", 404);
}

/// <param name="Sinonimos">Palabras con las que la gente nombra este servicio.</param>
public sealed record Servicio(string Id, string Nombre, int DuracionMin, IReadOnlyList<string> Sinonimos);

/// <summary>Quien o lo que atiende: una médica, un peluquero, una cancha.</summary>
public sealed record Recurso(string Id, string Nombre, string ServicioId, string Lugar, IReadOnlyList<Bloque> Agenda);

/// <param name="Dias">0 = domingo ... 6 = sábado.</param>
/// <param name="Desde">Hora local "HH:MM".</param>
/// <param name="Hasta">Hora local "HH:MM".</param>
public sealed record Bloque(IReadOnlyList<int> Dias, string Desde, string Hasta);

public sealed record Reglas(
    int DiasVisibles, int AnticipacionMinimaMin, int HorasMinimasCancelacion, int MaxReservasActivas, ReglasOferta Oferta);

public sealed record ReglasOferta(int MaxAvisos, int MinutosVigencia);

public sealed record Documento(string Id, string Titulo, string Texto);

/// <param name="Instrucciones">Instrucciones propias del rubro, se suman a las reglas fijas del motor.</param>
/// <param name="Guardias">Situaciones que se responden con un texto fijo, sin pasar por la IA.</param>
public sealed record ConfigAsistente(string Nombre, string Instrucciones, IReadOnlyList<Guardia> Guardias);

public sealed record Guardia(Regex Patron, string Respuesta);

public enum Franja { Cualquiera, Manana, Tarde }

/// <summary>"Equipo" atiende turnos y trámites; "Admin" además administra usuarios y profesionales.</summary>
public enum Rol { Cliente, Equipo, Admin }

public enum Origen { Web, Asistente, ListaEspera }

/// <summary>Suspendida: la persona o quien atiende está de baja.</summary>
public enum EstadoReserva { Confirmada, Suspendida, Cancelada }

public enum EstadoOferta { Disponible, Aceptada, Perdida, Vencida }

public sealed record Persona(int Id, string Nombre, Rol Rol);

public sealed record NuevaPersona(string Documento, string Nombre, string Pin, Rol Rol = Rol.Cliente);

/// <param name="Turnos">Turnos próximos, confirmados o suspendidos.</param>
public sealed record Usuario(int Id, string Documento, string Nombre, Rol Rol, bool Activa, int Turnos);

public sealed record RecursoAdmin(
    string Id, string Nombre, string ServicioId, string Lugar, IReadOnlyList<Bloque> Agenda, bool Activo, int Turnos);

public record Cupo(int Id, string ServicioId, string Servicio, string Recurso, string Lugar, DateTime Inicio, DateTime Fin);

/// <param name="Cancelable">false cuando ya pasó el límite para cancelar sin ayuda.</param>
public sealed record Reserva(
    int Id, string ServicioId, string Servicio, string Recurso, string Lugar, DateTime Inicio, DateTime Fin,
    int ReservaId, EstadoReserva Estado, Origen Origen, bool Cancelable)
    : Cupo(Id, ServicioId, Servicio, Recurso, Lugar, Inicio, Fin);

public sealed record Espera(int Id, string ServicioId, string Servicio, Franja Franja, DateTime Creada);

public sealed record VistaOferta(Cupo Cupo, DateTime Vence, EstadoOferta Estado);

public sealed record Mensaje(int Id, string Texto, string? Enlace, DateTime Creado, bool Leido);
