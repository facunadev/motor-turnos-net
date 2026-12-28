namespace MotorTurnos;

public sealed class Cancelaciones(Contexto ctx, Mensajeria mensajeria, ListaEspera espera)
{
    private sealed class Previa
    {
        public int CupoId { get; init; }
        public int PersonaId { get; init; }
    }

    /// <summary>
    /// Cancela y, si hay gente esperando, le ofrece el lugar. Devuelve a cuántas personas avisó.
    /// </summary>
    /// <param name="personaId">Quién cancela su turno. null = cancela el equipo, que no tiene límite de horas.</param>
    public async Task<int> CancelarAsync(int reservaId, int? personaId)
    {
        var config = ctx.Config;
        var avisados = await ctx.Db.TransaccionAsync(async q =>
        {
            var previa = await q.PrimeroAsync<Previa>(
                "select cupo_id, persona_id from turnos.reservas where id = @reservaId and negocio_id = @negocio",
                new { reservaId, negocio = config.Id });
            // El mismo error si no existe o si es ajena: no revela turnos de otras personas.
            if (previa is null || (personaId is not null && previa.PersonaId != personaId))
            {
                throw new ErrorTurnos("reserva_inexistente", "No encontramos ese turno.", 404);
            }
            var cupo = (await q.PrimeroAsync<FilaCupo>(
                $"select {FilaCupo.Columnas} from turnos.cupos c {FilaCupo.UnirRecurso} where c.id = @id for no key update of c",
                new { id = previa.CupoId }))!;
            var falta = cupo.Inicio - ctx.Ahora;
            if (falta <= TimeSpan.Zero) throw new ErrorTurnos("reserva_pasada", "Ese turno ya pasó.", 410);
            var minimo = config.Reglas.HorasMinimasCancelacion;
            if (personaId is not null && falta < TimeSpan.FromHours(minimo))
            {
                throw new ErrorTurnos("cancelacion_tardia", $"Faltan menos de {minimo} horas: para cancelar comunicate con {config.Nombre}.");
            }
            var canceladas = await q.EjecutarAsync(
                "update turnos.reservas set estado = 'cancelada', cancelada = @t where id = @reservaId and estado <> 'cancelada'",
                new { reservaId, t = ctx.Ahora });
            if (canceladas == 0) throw new ErrorTurnos("ya_cancelada", "Ese turno ya estaba cancelado.");

            var turno = $"{config.NombreServicio(cupo.ServicioId)} del {ctx.Legible(cupo.Inicio)}";
            await mensajeria.EncolarAsync(q, previa.PersonaId, personaId is null
                ? $"{config.Nombre} tuvo que cancelar tu turno de {turno}. Podés elegir otro horario desde la app."
                : $"Cancelaste tu turno de {turno}.");
            return await espera.OfrecerCupoAsync(q, cupo, previa.PersonaId);
        });
        await mensajeria.DespacharAsync();
        return avisados;
    }
}
