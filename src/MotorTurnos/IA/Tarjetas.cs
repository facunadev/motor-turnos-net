using System.Text.Json.Serialization;

namespace MotorTurnos.IA;

/// <summary>Lo que la app dibuja con botones debajo de la respuesta. Sale de la base, nunca del texto del modelo.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "tipo")]
[JsonDerivedType(typeof(TarjetaCupos), "cupos")]
[JsonDerivedType(typeof(TarjetaReservas), "reservas")]
[JsonDerivedType(typeof(TarjetaEspera), "espera")]
[JsonDerivedType(typeof(TarjetaFuentes), "fuentes")]
public abstract record Tarjeta;

public sealed record TarjetaCupos(IReadOnlyList<Cupo> Cupos) : Tarjeta;
public sealed record TarjetaReservas(IReadOnlyList<Reserva> Reservas) : Tarjeta;
public sealed record TarjetaEspera(string ServicioId, string Servicio, Franja Franja) : Tarjeta;
public sealed record TarjetaFuentes(IReadOnlyList<Fuente> Fuentes) : Tarjeta;

public sealed record Fuente(string Id, string Titulo);

public enum Autor { Persona, Asistente }

/// <summary>
/// IA: respondió el modelo. Guiado: sin modelo. Fijo: respuesta de seguridad.
/// Detenida: pregunta que la persona frenó.
/// </summary>
public enum Modo { Ia, Guiado, Fijo, Detenida }

public sealed record MensajeChat(int Id, Autor Autor, string Texto, IReadOnlyList<Tarjeta> Tarjetas, Modo Modo, DateTime Creado);
