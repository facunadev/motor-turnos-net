// El mismo motor con otro rubro: una peluquería. No se cambia ni una línea del motor.
// Ejecutar con: dotnet run --project ejemplos/Peluqueria
using MotorTurnos;
using MotorTurnos.IA;

var peluqueria = new ConfigNegocio
{
    // Un nombre por ejecución: así cada vez empieza de cero sin borrar nada.
    Id = $"tijera-{Guid.NewGuid():N}",
    Nombre = "Peluquería Tijera",
    ZonaHoraria = "America/Argentina/Buenos_Aires",
    Servicios = [new("corte", "Corte", 30, ["cortarme", "cortar", "pelo"]), new("color", "Color", 90, ["tintura", "teñir", "mechas"])],
    Recursos =
    [
        new("leo", "Leo", "corte", "Sillón 1", [new([2, 3, 4, 5, 6], "10:00", "19:00")]),
        new("mica", "Mica", "color", "Sillón 2", [new([4, 5, 6], "10:00", "19:00")]),
    ],
    Reglas = new(DiasVisibles: 14, AnticipacionMinimaMin: 30, HorasMinimasCancelacion: 3, MaxReservasActivas: 2, new(MaxAvisos: 3, MinutosVigencia: 15)),
    Conocimiento = [new("alergia", "Prueba de alergia", "Antes de la primera tintura hacemos una prueba de alergia 48 horas antes, sin cargo.")],
    Asistente = new("Tijerita", "Tratás a la gente con humor, sin exagerar.", []),
};

var conexion = Environment.GetEnvironmentVariable("DATABASE_URL") ?? "postgres://turnos:turnos@localhost:5433/turnos";
await using var db = new BaseDatos(conexion);
await db.EjecutarAsync(Motor.Esquema);
var motor = new Motor(new() { Config = peluqueria, Db = db, Secreto = "ejemplo", UrlBase = "https://tijera.example" });
await motor.Agenda.GenerarAsync();
var ana = await motor.Personas.CrearAsync(new("1", "Ana", "1111"));
var beto = await motor.Personas.CrearAsync(new("2", "Beto", "2222"));

const string pregunta = "Quiero cortarme el pelo a la tarde";
var chat = await motor.Asistente.ConversarAsync(new(), ana, pregunta);
Console.WriteLine($"Ana: {pregunta}\n{peluqueria.Asistente.Nombre}: {chat.Texto}");
foreach (var c in chat.Tarjetas.OfType<TarjetaCupos>().SelectMany(t => t.Cupos)) Console.WriteLine($"  - {motor.Contexto.Legible(c.Inicio)} con {c.Recurso}");

var cupo = (await motor.Agenda.BuscarAsync(new("corte"))).Last();
var reserva = await motor.Reservas.ReservarAsync(ana.Id, cupo.Id);
await motor.Espera.AnotarseAsync(beto.Id, "corte", Franja.Cualquiera);
await motor.Cancelaciones.CancelarAsync(reserva.ReservaId, ana.Id);
Console.WriteLine($"\nAna canceló. Mensaje para Beto: {(await motor.Mensajeria.BandejaAsync(beto.Id)).Last().Texto}");
