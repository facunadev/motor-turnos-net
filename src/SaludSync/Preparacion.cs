using MotorTurnos;

namespace SaludSync;

/// <summary>Deja la base lista y extiende la agenda una vez por día. Repetirlo no cambia nada.</summary>
public sealed class Preparacion(Motor motor, Demo demo, Ordenes ordenes)
{
    private readonly SemaphoreSlim _turno = new(1);
    private DateOnly? _dia;

    public async Task AsegurarAsync()
    {
        var hoy = motor.Contexto.Hoy;
        if (_dia == hoy) return;
        await _turno.WaitAsync();
        try
        {
            if (_dia == hoy) return;
            var db = motor.Contexto.Db;
            // La tabla más nueva de cada parte: si falta alguna, el script completa lo que haga falta.
            // La del motor puede estar sola, porque el ejemplo de la peluquería usa la misma base.
            if (!await db.PrimeroAsync<bool>("select to_regclass('turnos.detenciones') is not null and to_regclass('saludsync.ordenes') is not null"))
            {
                await db.EjecutarAsync(Motor.Esquema + Ordenes.Esquema);
            }
            await motor.Agenda.GenerarAsync();
            await demo.SembrarAsync();
            await ordenes.BorrarImagenesViejasAsync();
            // Si algo falla no se llega acá, y el próximo pedido lo intenta de nuevo.
            _dia = hoy;
        }
        finally
        {
            _turno.Release();
        }
    }
}

/// <summary>Hace la preparación al arrancar y cada día, aunque nadie entre al sitio.</summary>
public sealed class TareaDiaria(Preparacion preparacion, ILogger<TareaDiaria> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken cancelar)
    {
        using var reloj = new PeriodicTimer(TimeSpan.FromMinutes(30));
        do
        {
            try
            {
                await preparacion.AsegurarAsync();
            }
            catch (Exception e)
            {
                log.LogError(e, "No se pudo preparar la base");
            }
        }
        while (await reloj.WaitForNextTickAsync(cancelar));
    }
}
