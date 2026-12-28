namespace MotorTurnos;

/// <summary>Punto de entrada: arma todas las partes del motor para un negocio.</summary>
public sealed class Motor
{
    public Motor(Contexto contexto)
    {
        Contexto = contexto;
        Agenda = new(contexto);
        Mensajeria = new(contexto);
        Personas = new(contexto);
        Limites = new(contexto);
        Reservas = new(contexto, Mensajeria);
        Espera = new(contexto, Mensajeria, Reservas);
        Cancelaciones = new(contexto, Mensajeria, Espera);
        Administracion = new(contexto, Agenda, Mensajeria);
        IA = new(contexto);
        Recuperacion = new(contexto, IA);
        Asistente = new(contexto, Agenda, Reservas, IA, Recuperacion);
    }

    public Contexto Contexto { get; }
    public Agenda Agenda { get; }
    public Mensajeria Mensajeria { get; }
    public Personas Personas { get; }
    public Limites Limites { get; }
    public Reservas Reservas { get; }
    public ListaEspera Espera { get; }
    public Cancelaciones Cancelaciones { get; }
    public Administracion Administracion { get; }
    public IA.ControlIA IA { get; }
    public IA.Recuperacion Recuperacion { get; }
    public IA.Asistente Asistente { get; }

    /// <summary>Script que crea o actualiza las tablas. Repetirlo no cambia nada.</summary>
    public static string Esquema { get; } = LeerEsquema();

    private static string LeerEsquema()
    {
        using var lector = new StreamReader(typeof(Motor).Assembly.GetManifestResourceStream("esquema.sql")!);
        return lector.ReadToEnd();
    }
}
