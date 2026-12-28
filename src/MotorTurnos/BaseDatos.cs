using Dapper;
using Npgsql;

namespace MotorTurnos;

/// <summary>Consultas sueltas o dentro de una transacción: el código que las usa es el mismo.</summary>
public interface IConsulta
{
    Task<List<T>> ListarAsync<T>(string sql, object? valores = null);
    /// <summary>La primera fila, o null si no hay ninguna.</summary>
    Task<T?> PrimeroAsync<T>(string sql, object? valores = null);
    /// <summary>Devuelve la cantidad de filas afectadas.</summary>
    Task<int> EjecutarAsync(string sql, object? valores = null);
}

/// <summary>PostgreSQL: local con Docker, Supabase u otro servicio en producción.</summary>
public sealed class BaseDatos : IConsulta, IAsyncDisposable
{
    private readonly NpgsqlDataSource _origen;

    static BaseDatos() => DefaultTypeMap.MatchNamesWithUnderscores = true;

    /// <param name="conexion">Acepta el formato postgres://usuario:clave@servidor/base y el propio de Npgsql.</param>
    /// <param name="certificado">Autoridad que firma el certificado del servidor. Con ella se exige TLS verificado.</param>
    public BaseDatos(string conexion, int maximo = 10, string? certificado = null)
    {
        var opciones = new NpgsqlConnectionStringBuilder(TraducirUrl(conexion))
        {
            MaxPoolSize = maximo,
            Timeout = 5,
            CommandTimeout = 10,
            // El pooler de Supabase en modo transacción no conserva el estado de la conexión.
            NoResetOnClose = true,
        };
        if (certificado is not null) opciones.SslMode = SslMode.VerifyFull;
        var constructor = new NpgsqlDataSourceBuilder(opciones.ConnectionString);
        if (certificado is not null)
        {
            var autoridades = new System.Security.Cryptography.X509Certificates.X509Certificate2Collection();
            autoridades.ImportFromPem(certificado);
            constructor.UseRootCertificates(autoridades);
        }
        _origen = constructor.Build();
    }

    public async Task<List<T>> ListarAsync<T>(string sql, object? valores = null)
    {
        await using var c = await _origen.OpenConnectionAsync();
        return (await c.QueryAsync<T>(sql, valores)).AsList();
    }

    public async Task<T?> PrimeroAsync<T>(string sql, object? valores = null)
    {
        await using var c = await _origen.OpenConnectionAsync();
        return await c.QueryFirstOrDefaultAsync<T>(sql, valores);
    }

    public async Task<int> EjecutarAsync(string sql, object? valores = null)
    {
        await using var c = await _origen.OpenConnectionAsync();
        return await c.ExecuteAsync(sql, valores);
    }

    /// <summary>Ejecuta todo o nada: si algo falla, no queda ningún cambio a medias.</summary>
    public async Task<T> TransaccionAsync<T>(Func<IConsulta, Task<T>> trabajo)
    {
        await using var c = await _origen.OpenConnectionAsync();
        // Si "trabajo" lanza un error, al salir del bloque se deshace la transacción.
        await using var t = await c.BeginTransactionAsync();
        var resultado = await trabajo(new EnTransaccion(c, t));
        await t.CommitAsync();
        return resultado;
    }

    public Task TransaccionAsync(Func<IConsulta, Task> trabajo) =>
        TransaccionAsync(async q => { await trabajo(q); return true; });

    public ValueTask DisposeAsync() => _origen.DisposeAsync();

    private sealed class EnTransaccion(NpgsqlConnection c, NpgsqlTransaction t) : IConsulta
    {
        public async Task<List<T>> ListarAsync<T>(string sql, object? valores = null) =>
            (await c.QueryAsync<T>(sql, valores, t)).AsList();

        public Task<T?> PrimeroAsync<T>(string sql, object? valores = null) =>
            c.QueryFirstOrDefaultAsync<T>(sql, valores, t);

        public Task<int> EjecutarAsync(string sql, object? valores = null) => c.ExecuteAsync(sql, valores, t);
    }

    /// <summary>Supabase y otros servicios entregan una URL, que Npgsql no entiende.</summary>
    public static string TraducirUrl(string conexion)
    {
        if (!conexion.StartsWith("postgres://") && !conexion.StartsWith("postgresql://")) return conexion;
        var url = new Uri(conexion);
        var cuenta = url.UserInfo.Split(':', 2);
        var r = new NpgsqlConnectionStringBuilder
        {
            Host = url.Host,
            Port = url.Port > 0 ? url.Port : 5432,
            Database = Uri.UnescapeDataString(url.AbsolutePath.TrimStart('/')),
            Username = Uri.UnescapeDataString(cuenta[0]),
        };
        if (cuenta.Length > 1) r.Password = Uri.UnescapeDataString(cuenta[1]);
        foreach (var par in url.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var partes = par.Split('=', 2);
            if (partes[0] == "sslmode" && partes.Length > 1) r.SslMode = Enum.Parse<SslMode>(partes[1].Replace("-", ""), ignoreCase: true);
        }
        return r.ConnectionString;
    }
}
