using System.Text.RegularExpressions;

namespace MotorTurnos.Pruebas;

/// <summary>El motor completo para un negocio de prueba, con una base propia y cuatro personas.</summary>
public sealed class Escenario : IAsyncDisposable
{
    /// <summary>Un negocio que no es de salud, para comprobar que el motor no depende del rubro.</summary>
    public static readonly ConfigNegocio Cancha = new()
    {
        Id = "cancha",
        Nombre = "Club de prueba",
        ZonaHoraria = "America/Argentina/Buenos_Aires",
        Servicios = [new("padel", "Pádel", 60, ["paddle"]), new("futbol", "Fútbol 5", 60, ["futbol", "fulbito"])],
        Recursos =
        [
            new("p1", "Cancha 1", "padel", "Sede Norte", [new([1, 2, 3, 4, 5], "09:00", "12:00"), new([1, 3], "18:00", "20:00")]),
            new("f1", "Cancha 2", "futbol", "Sede Norte", [new([1, 2, 3, 4, 5], "09:30", "12:30")]),
        ],
        Reglas = new(DiasVisibles: 7, AnticipacionMinimaMin: 60, HorasMinimasCancelacion: 24, MaxReservasActivas: 3, new(MaxAvisos: 3, MinutosVigencia: 20)),
        Conocimiento =
        [
            new("lluvia", "Lluvia", "Si llueve, las canchas descubiertas se reprograman sin costo."),
            new("pagos", "Medios de pago", "Se paga en efectivo o con transferencia al llegar."),
        ],
        Asistente = new("Canchero", "Hablás de deportes.", [new(new Regex("me lesion[eé]", RegexOptions.IgnoreCase), "Llamá a emergencias.")]),
    };

    /// <summary>Lunes 4 de enero de 2027, 08:30 en Buenos Aires.</summary>
    public static readonly DateTime Lunes = new(2027, 1, 4, 11, 30, 0, DateTimeKind.Utc);

    private readonly BaseTemporal _base;

    private Escenario(BaseTemporal b, RelojFijo reloj, Motor motor, List<int> personas) =>
        (_base, Reloj, Motor, Personas) = (b, reloj, motor, personas);

    public RelojFijo Reloj { get; }
    public Motor Motor { get; }
    public List<int> Personas { get; }
    public BaseDatos Db => _base.Db;

    public static async Task<Escenario> CrearAsync(int cantidad = 4)
    {
        var b = await BaseTemporal.CrearAsync();
        await b.Db.EjecutarAsync(Motor.Esquema);
        var reloj = new RelojFijo(Lunes);
        var motor = new Motor(new() { Config = Cancha, Db = b.Db, Secreto = "secreto-de-prueba", UrlBase = "http://prueba", Reloj = reloj });
        await motor.Agenda.GenerarAsync();
        var personas = new List<int>();
        for (var i = 1; i <= cantidad; i++) personas.Add((await motor.Personas.CrearAsync(new($"{i}", $"Persona {i}", "1234"))).Id);
        return new(b, reloj, motor, personas);
    }

    public Task<List<Cupo>> Padel(string? desde = null, string? hasta = null, Franja franja = Franja.Cualquiera) =>
        Motor.Agenda.BuscarAsync(new("padel", desde is null ? null : DateOnly.Parse(desde), hasta is null ? null : DateOnly.Parse(hasta), franja));

    public async Task<string> UltimoMensaje(int persona) => (await Motor.Mensajeria.BandejaAsync(persona)).LastOrDefault()?.Texto ?? "";

    /// <summary>Comprueba que falle con ese código y devuelve el error.</summary>
    public static async Task<ErrorTurnos> Falla(string codigo, Task tarea)
    {
        var e = await Assert.ThrowsAsync<ErrorTurnos>(() => tarea);
        Assert.Equal(codigo, e.Codigo);
        return e;
    }

    /// <summary>Espera a que todas terminen, bien o mal. En cada lugar queda el error, o null si salió bien.</summary>
    public static async Task<ErrorTurnos?[]> TodasAsync(IEnumerable<Task> tareas) => await Task.WhenAll(tareas.Select(async t =>
    {
        try { await t; return null; } catch (ErrorTurnos e) { return e; }
    }));

    public ValueTask DisposeAsync() => _base.DisposeAsync();
}
