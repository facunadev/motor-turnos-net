namespace MotorTurnos.Pruebas;

/// <summary>Una base nueva por prueba: corren en paralelo sin pisarse. Se borra al terminar.</summary>
public sealed class BaseTemporal : IAsyncDisposable
{
    /// <summary>Por defecto, la base de docker-compose.yml.</summary>
    private static readonly string Servidor =
        Environment.GetEnvironmentVariable("URL_DB_TEST") ?? "postgres://turnos:turnos@localhost:5433/turnos";

    private readonly string _nombre;

    private BaseTemporal(string nombre)
    {
        _nombre = nombre;
        Conexion = new Npgsql.NpgsqlConnectionStringBuilder(BaseDatos.TraducirUrl(Servidor)) { Database = nombre }.ConnectionString;
        Db = new BaseDatos(Conexion, maximo: 20);
    }

    public string Conexion { get; }
    public BaseDatos Db { get; }

    public static async Task<BaseTemporal> CrearAsync()
    {
        var nombre = $"prueba_{Guid.NewGuid():N}";
        await using var admin = new BaseDatos(Servidor, maximo: 1);
        await admin.EjecutarAsync($"create database {nombre}");
        return new(nombre);
    }

    public async ValueTask DisposeAsync()
    {
        await Db.DisposeAsync();
        await using var admin = new BaseDatos(Servidor, maximo: 1);
        await admin.EjecutarAsync($"drop database {_nombre} with (force)");
    }
}
