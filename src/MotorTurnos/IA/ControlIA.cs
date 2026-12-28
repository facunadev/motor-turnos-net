using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace MotorTurnos.IA;

public sealed record LimitesIA
{
    /// <summary>Tiempo máximo de cada llamada.</summary>
    public TimeSpan Espera { get; init; } = TimeSpan.FromSeconds(20);
    /// <summary>Tope de tokens en 24 horas. Al llegar, se sigue sin IA.</summary>
    public int TokensPorDia { get; init; } = 500_000;
    /// <summary>Con esta cantidad de errores en un minuto se deja de llamar por un rato.</summary>
    public int ErroresPorMinuto { get; init; } = 3;
}

public sealed class IANoDisponible(string mensaje, Exception? causa = null) : Exception(mensaje, causa);

/// <summary>La persona tocó "Detener". No es una falla: no se responde en modo guiado ni cuenta como error.</summary>
public sealed class ConsultaDetenida() : Exception("La persona detuvo la consulta");

/// <summary>Única puerta de salida hacia los modelos: controla el gasto, corta si falla y mide todo.</summary>
public sealed class ControlIA(Contexto ctx)
{
    public Task<RespuestaIA> CompletarAsync(
        IProveedorIA proveedor, LimitesIA limites, string operacion, PedidoIA pedido, CancellationToken detener = default) =>
        ControlarAsync(proveedor.Modelo, limites, operacion, async cancelar =>
        {
            var r = await proveedor.CompletarAsync(pedido, cancelar);
            var herramientas = string.Join(", ", r.Llamadas.Select(l => l.Nombre));
            return (r, r.TokensEntrada, r.TokensSalida, herramientas == "" ? null : herramientas);
        }, detener);

    public Task<float[][]> VectorizarAsync(
        IProveedorEmbeddings proveedor, LimitesIA limites, string operacion, IReadOnlyList<string> textos, CancellationToken detener = default) =>
        ControlarAsync(proveedor.Modelo, limites, operacion, async cancelar =>
        {
            var (vectores, tokens) = await proveedor.VectorizarAsync(textos, cancelar);
            return (vectores, tokens, 0, (string?)null);
        }, detener);

    private sealed class Uso
    {
        public long Tokens { get; init; }
        public int Errores { get; init; }
    }

    private async Task<T> ControlarAsync<T>(
        string modelo, LimitesIA limites, string operacion,
        Func<CancellationToken, Task<(T Resultado, int Entrada, int Salida, string? Detalle)>> llamar, CancellationToken detener)
    {
        var uso = (await ctx.Db.PrimeroAsync<Uso>(
            """
            select coalesce(sum(tokens_entrada + tokens_salida), 0)::bigint as tokens,
                   (count(*) filter (where estado = 'error' and creado > @t - interval '1 minute'))::int as errores
            from turnos.ia_registros where negocio_id = @negocio and creado > @t - interval '24 hours'
            """, new { negocio = ctx.Config.Id, t = ctx.Ahora }))!;
        if (uso.Tokens >= limites.TokensPorDia) throw new IANoDisponible("Se alcanzó el tope diario de tokens");
        if (uso.Errores >= limites.ErroresPorMinuto) throw new IANoDisponible("Corte preventivo por errores repetidos");
        if (detener.IsCancellationRequested) throw new ConsultaDetenida();

        var inicio = Stopwatch.GetTimestamp();
        // Se corta por lo que pase primero: el tiempo máximo o que la persona toque "Detener".
        using var corte = CancellationTokenSource.CreateLinkedTokenSource(detener);
        corte.CancelAfter(limites.Espera);
        (T Resultado, int Entrada, int Salida, string? Detalle) r;
        try
        {
            r = await llamar(corte.Token);
        }
        catch (Exception) when (detener.IsCancellationRequested)
        {
            await RegistrarAsync("detenida", 0, 0, null);
            throw new ConsultaDetenida();
        }
        catch (Exception e)
        {
            var motivo = corte.IsCancellationRequested ? $"Pasaron {limites.Espera.TotalSeconds} s sin respuesta" : e.Message;
            await RegistrarAsync("error", 0, 0, motivo[..Math.Min(motivo.Length, 300)]);
            throw new IANoDisponible("El modelo no respondió", e);
        }
        await RegistrarAsync("ok", r.Entrada, r.Salida, r.Detalle);
        return r.Resultado;

        async Task RegistrarAsync(string estado, int entrada, int salida, string? detalle)
        {
            var latencia = (int)Stopwatch.GetElapsedTime(inicio).TotalMilliseconds;
            ctx.Log.LogInformation(
                "IA {Operacion} {Modelo} {Estado} {LatenciaMs} ms, tokens {TokensEntrada} + {TokensSalida} {Detalle}",
                operacion, modelo, estado, latencia, entrada, salida, detalle);
            await ctx.Db.EjecutarAsync(
                """
                insert into turnos.ia_registros (negocio_id, operacion, modelo, estado, latencia_ms, tokens_entrada, tokens_salida, detalle, creado)
                values (@negocio, @operacion, @modelo, @estado, @latencia, @entrada, @salida, @detalle, @t)
                """, new { negocio = ctx.Config.Id, operacion, modelo, estado, latencia, entrada, salida, detalle, t = ctx.Ahora });
        }
    }
}
