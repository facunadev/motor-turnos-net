namespace MotorTurnos;

public sealed class Personas(Contexto ctx)
{
    public const string CuentaInactiva = "Esta cuenta está dada de baja. Comunicate con recepción para reactivarla.";

    // Hash de relleno: así tarda lo mismo si el documento no existe y no se puede adivinar cuáles sí.
    private static readonly string Relleno = Pin.Hashear("sin-uso");

    private sealed class Fila
    {
        public int Id { get; init; }
        public string Nombre { get; init; } = "";
        public string Rol { get; init; } = "";
        public bool Activa { get; init; }
        public string PinHash { get; init; } = "";

        public Persona APersona() => new(Id, Nombre, Enums.Leer<Rol>(Rol));
    }

    /// <param name="q">Para crearla dentro de una transacción ya abierta.</param>
    public async Task<Persona> CrearAsync(NuevaPersona datos, IConsulta? q = null)
    {
        var fila = await (q ?? ctx.Db).PrimeroAsync<Fila>(
            """
            insert into turnos.personas (negocio_id, documento, nombre, rol, pin_hash)
            values (@negocio, @documento, @nombre, @rol, @pinHash)
            on conflict (negocio_id, documento) do nothing returning id, nombre, rol
            """,
            new { negocio = ctx.Config.Id, documento = datos.Documento, nombre = datos.Nombre, rol = datos.Rol.Texto(), pinHash = Pin.Hashear(datos.Pin) });
        return fila?.APersona() ?? throw new ErrorTurnos("documento_repetido", "Ya hay un usuario con ese documento.");
    }

    public async Task<Persona> IngresarAsync(string documento, string pin)
    {
        var fila = await ctx.Db.PrimeroAsync<Fila>(
            "select id, nombre, rol, activa, pin_hash from turnos.personas where negocio_id = @negocio and documento = @documento",
            new { negocio = ctx.Config.Id, documento });
        var correcto = Pin.Correcto(pin, fila?.PinHash ?? Relleno);
        if (fila is null || !correcto) throw new ErrorTurnos("ingreso_invalido", "El documento o el PIN no coinciden.", 401);
        if (!fila.Activa) throw new ErrorTurnos("cuenta_inactiva", CuentaInactiva, 403);
        return fila.APersona();
    }

    /// <summary>Solo cuentas activas: una baja corta también las sesiones abiertas.</summary>
    public async Task<Persona?> BuscarAsync(int id)
    {
        var fila = await ctx.Db.PrimeroAsync<Fila>(
            "select id, nombre, rol from turnos.personas where negocio_id = @negocio and id = @id and activa",
            new { negocio = ctx.Config.Id, id });
        return fila?.APersona();
    }
}
