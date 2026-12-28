using System.Collections.Concurrent;
using MotorTurnos;

namespace SaludSync;

public sealed record CuentaDemo(string Documento, string Nombre, string Pin, string Detalle);

/// <summary>Cuentas inventadas. Se muestran en la pantalla de ingreso para que cualquiera pueda probar la app.</summary>
public sealed class Demo(Motor motor)
{
    private sealed record Cuenta(string Documento, string Nombre, string Pin, Rol Rol, string Detalle, bool Espera = false);

    private static readonly Cuenta[] Cuentas =
    [
        new("10000001", "Marta Benítez", "1111", Rol.Cliente, "Paciente"),
        new("10000002", "Julián Sosa", "2222", Rol.Cliente, "Paciente, espera un turno de Cardiología", Espera: true),
        new("10000003", "Carla Medina", "3333", Rol.Cliente, "Paciente, espera un turno de Cardiología", Espera: true),
        new("90000001", "Recepción", "9999", Rol.Equipo, "Atiende turnos, órdenes y lista de espera"),
        new("90000002", "Administración", "8888", Rol.Admin, "Además administra usuarios y profesionales"),
    ];

    /// <summary>Su PIN está publicado para poder probar el sitio. Si se pierde, nadie más podría administrar.</summary>
    public static readonly string DocumentoAdmin = Cuentas.Single(c => c.Rol == Rol.Admin).Documento;

    // Verificar un PIN es lento a propósito: se recuerda el resultado mientras el PIN no cambie.
    private readonly ConcurrentDictionary<string, bool> _verificados = new();

    public Task SembrarAsync() => motor.Contexto.Db.TransaccionAsync(async q =>
    {
        // Si dos copias arrancan a la vez, la segunda espera y encuentra las cuentas hechas.
        await q.EjecutarAsync("select pg_advisory_xact_lock(720415)");
        var cargadas = await q.ListarAsync<string>(
            "select documento from turnos.personas where negocio_id = @negocio", new { negocio = motor.Contexto.Config.Id });
        foreach (var c in Cuentas.Where(c => !cargadas.Contains(c.Documento)))
        {
            var p = await motor.Personas.CrearAsync(new(c.Documento, c.Nombre, c.Pin, c.Rol), q);
            if (c.Espera) await motor.Espera.AnotarseAsync(p.Id, "cardiologia", Franja.Cualquiera, q);
        }
    });

    private sealed class Fila
    {
        public string Documento { get; init; } = "";
        public string Nombre { get; init; } = "";
        public string PinHash { get; init; } = "";
    }

    /// <summary>Las cuentas que la pantalla de ingreso puede ofrecer: están activas y conservan su PIN.</summary>
    public async Task<List<CuentaDemo>> DisponiblesAsync()
    {
        var filas = await motor.Contexto.Db.ListarAsync<Fila>(
            """
            select documento, nombre, pin_hash from turnos.personas
            where negocio_id = @negocio and activa and documento = any(@documentos)
            """, new { negocio = motor.Contexto.Config.Id, documentos = Cuentas.Select(c => c.Documento).ToArray() });
        return [.. Cuentas
            .Join(filas, c => c.Documento, f => f.Documento, (c, f) => (Cuenta: c, Fila: f))
            .Where(x => _verificados.GetOrAdd(x.Fila.PinHash, hash => Pin.Correcto(x.Cuenta.Pin, hash)))
            .Select(x => new CuentaDemo(x.Cuenta.Documento, x.Fila.Nombre, x.Cuenta.Pin, x.Cuenta.Detalle))];
    }
}
