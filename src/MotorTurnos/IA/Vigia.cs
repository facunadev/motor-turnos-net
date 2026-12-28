namespace MotorTurnos.IA;

/// <summary>
/// Mientras se responde, mira si la persona frenó la consulta y corta la llamada al modelo.
/// Mira la base y no la memoria porque el aviso puede llegar a otra copia del servidor.
/// </summary>
internal sealed class Vigia : IAsyncDisposable
{
    private static readonly TimeSpan Pausa = TimeSpan.FromMilliseconds(500);

    private readonly Contexto _ctx;
    private readonly int _personaId;
    private readonly Guid _consulta;
    private readonly CancellationTokenSource _detener = new();
    private readonly CancellationTokenSource _fin = new();
    private readonly Task _ronda;

    public Vigia(Contexto ctx, int personaId, Guid consulta)
    {
        (_ctx, _personaId, _consulta) = (ctx, personaId, consulta);
        _ronda = RondaAsync();
    }

    /// <summary>Se activa cuando la persona frena la consulta.</summary>
    public CancellationToken Detener => _detener.Token;

    private async Task RevisarAsync()
    {
        var frenada = await _ctx.Db.PrimeroAsync<bool>(
            "select true from turnos.detenciones where negocio_id = @negocio and persona_id = @persona and consulta = @consulta",
            new { negocio = _ctx.Config.Id, persona = _personaId, consulta = _consulta });
        if (frenada) await _detener.CancelAsync();
    }

    private async Task RondaAsync()
    {
        while (!_fin.IsCancellationRequested && !_detener.IsCancellationRequested)
        {
            // Si la base falla un momento, se vuelve a mirar en la próxima vuelta.
            try { await RevisarAsync(); } catch (Exception) { }
            await Task.Delay(Pausa, _fin.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>Última mirada antes de guardar la respuesta.</summary>
    public async Task ComprobarAsync()
    {
        await RevisarAsync();
        if (_detener.IsCancellationRequested) throw new ConsultaDetenida();
    }

    public async ValueTask DisposeAsync()
    {
        await _fin.CancelAsync();
        await _ronda;
        _fin.Dispose();
        _detener.Dispose();
    }
}
