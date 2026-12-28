using Microsoft.Extensions.Logging;

namespace MotorTurnos;

public sealed record Aviso(int PersonaId, string Texto, string? Enlace);

/// <summary>
/// Por dónde salen los avisos. Para usar WhatsApp, Telegram o correo real alcanza
/// con escribir otra clase con este método: el resto del motor no cambia.
/// </summary>
public interface ICanal
{
    string Nombre { get; }
    Task EnviarAsync(Aviso aviso);
}

/// <summary>No envía nada afuera: el mensaje solo se ve en la bandeja de la app.</summary>
public sealed class CanalSimulado : ICanal
{
    public string Nombre => "simulado";
    public Task EnviarAsync(Aviso aviso) => Task.CompletedTask;
}

public sealed class Mensajeria(Contexto ctx)
{
    private sealed class Pendiente
    {
        public int Id { get; init; }
        public int PersonaId { get; init; }
        public string Texto { get; init; } = "";
        public string? Enlace { get; init; }
    }

    /// <summary>Guarda el aviso dentro de la misma transacción que el cambio que lo causó.</summary>
    public Task EncolarAsync(IConsulta q, int personaId, string texto, string? enlace = null) => q.EjecutarAsync(
        "insert into turnos.mensajes (negocio_id, persona_id, texto, enlace) values (@negocio, @personaId, @texto, @enlace)",
        new { negocio = ctx.Config.Id, personaId, texto, enlace });

    /// <summary>Envía lo pendiente después de confirmar la transacción. Un envío fallido nunca deshace un turno.</summary>
    public async Task DespacharAsync()
    {
        var pendientes = await ctx.Db.ListarAsync<Pendiente>(
            """
            update turnos.mensajes set estado = 'enviado' where negocio_id = @negocio and estado = 'pendiente'
            returning id, persona_id, texto, enlace
            """, new { negocio = ctx.Config.Id });
        await Task.WhenAll(pendientes.Select(async m =>
        {
            try
            {
                await ctx.Canal.EnviarAsync(new(m.PersonaId, m.Texto, m.Enlace));
            }
            catch (Exception e)
            {
                ctx.Log.LogError(e, "No se pudo enviar el mensaje {Mensaje} por {Canal}", m.Id, ctx.Canal.Nombre);
                await ctx.Db.EjecutarAsync("update turnos.mensajes set estado = 'fallido' where id = @id", new { id = m.Id });
            }
        }));
    }

    private sealed class Fila
    {
        public int Id { get; init; }
        public string Texto { get; init; } = "";
        public string? Enlace { get; init; }
        public DateTime Creado { get; init; }
        public bool Leido { get; init; }
    }

    /// <summary>Los últimos 50 mensajes, del más viejo al más nuevo.</summary>
    public async Task<List<Mensaje>> BandejaAsync(int personaId)
    {
        var filas = await ctx.Db.ListarAsync<Fila>(
            """
            select id, texto, enlace, creado, leido from turnos.mensajes
            where negocio_id = @negocio and persona_id = @personaId order by id desc limit 50
            """, new { negocio = ctx.Config.Id, personaId });
        filas.Reverse();
        return filas.ConvertAll(m => new Mensaje(m.Id, m.Texto, m.Enlace, m.Creado, m.Leido));
    }

    public Task MarcarLeidosAsync(int personaId) => ctx.Db.EjecutarAsync(
        "update turnos.mensajes set leido = true where negocio_id = @negocio and persona_id = @personaId and not leido",
        new { negocio = ctx.Config.Id, personaId });
}
