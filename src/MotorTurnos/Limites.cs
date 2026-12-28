namespace MotorTurnos;

/// <summary>
/// Límite de peticiones por clave (una IP, una persona). La cuenta vive en la base
/// y no en memoria: así vale aunque haya varias copias del servidor.
/// </summary>
public sealed class Limites(Contexto ctx)
{
    public async Task ControlarAsync(string clave, int maximo, int segundos)
    {
        var t = new DateTimeOffset(ctx.Ahora).ToUnixTimeMilliseconds();
        var tramo = segundos * 1000L;
        var inicio = t / tramo * tramo;
        var ventana = DateTimeOffset.FromUnixTimeMilliseconds(inicio).UtcDateTime;
        var cuenta = await ctx.Db.PrimeroAsync<int>(
            """
            insert into turnos.limites (clave, ventana) values (@clave, @ventana)
            on conflict (clave, ventana) do update set cuenta = turnos.limites.cuenta + 1
            returning cuenta
            """, new { clave, ventana });
        if (cuenta == 1)
        {
            await ctx.Db.EjecutarAsync("delete from turnos.limites where clave = @clave and ventana < @ventana", new { clave, ventana });
        }
        if (cuenta > maximo)
        {
            var espera = (inicio + tramo - t + 999) / 1000;
            throw new ErrorTurnos("demasiados_pedidos", $"Hiciste muchos pedidos seguidos. Probá de nuevo en {espera} segundos.", 429);
        }
    }
}
