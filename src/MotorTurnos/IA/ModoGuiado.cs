using System.Text.RegularExpressions;

namespace MotorTurnos.IA;

/// <summary>Respaldo sin IA: reconoce palabras clave y muestra las mismas tarjetas.</summary>
internal sealed partial class ModoGuiado(Contexto ctx, Reservas reservas, Herramientas herramientas)
{
    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex Separadores();

    [GeneratedRegex(@" (cancel\w*|anul\w*|mis turnos|mi turno|tengo turnos?) ")]
    private static partial Regex PideSusTurnos();

    [GeneratedRegex(@" (requisitos?|cubre\w*|cobertura|prepar\w*|ayuno|llevar|pag\w*|cuesta|precio|orden|documentos?|obra social) ")]
    private static partial Regex PideInformacion();

    [GeneratedRegex(" (la|por la|a la) manana ")]
    private static partial Regex PideManana();

    private static string Aplanar(string texto) => Separadores().Replace(Conocimiento.Normalizar(texto), " ");

    public async Task<(string Texto, IReadOnlyList<Tarjeta> Tarjetas)> ResponderAsync(Persona persona, string texto)
    {
        var config = ctx.Config;
        var t = $" {Aplanar(texto)} ";

        if (PideSusTurnos().IsMatch(t))
        {
            var turnos = await reservas.DePersonaAsync(persona.Id);
            return turnos.Count > 0
                ? ("Estos son tus turnos. Si querés cancelar uno, usá su botón.", [new TarjetaReservas(turnos)])
                : ("No tenés turnos próximos.", []);
        }

        var servicio = config.Servicios.FirstOrDefault(s => s.Sinonimos.Prepend(s.Nombre).Any(p => t.Contains($" {Aplanar(p)} ")));
        if (servicio is not null && !PideInformacion().IsMatch(t))
        {
            var franja = t.Contains(" tarde ") ? Franja.Tarde : PideManana().IsMatch(t) ? Franja.Manana : Franja.Cualquiera;
            var espera = herramientas.Espera(servicio.Id, franja);
            if (t.Contains(" espera ")) return ($"Podés anotarte en la lista de espera de {servicio.Nombre}.", [espera]);
            var cupos = await herramientas.ProximosAsync(new(servicio.Id, Franja: franja));
            return cupos.Count > 0
                ? ($"Estos son los próximos horarios de {servicio.Nombre}. Elegí uno para reservarlo.", [new TarjetaCupos(cupos)])
                : ($"No quedan horarios de {servicio.Nombre} en esa franja. Podés anotarte en la lista de espera.", [espera]);
        }

        if (Conocimiento.Buscar(config.Conocimiento, texto, 1) is [var doc])
        {
            return (doc.Texto, [new TarjetaFuentes([new(doc.Id, doc.Titulo)])]);
        }
        var nombres = string.Join(", ", config.Servicios.Select(s => s.Nombre));
        return ($"Puedo buscarte turnos de {nombres}. Escribí cuál necesitás, o \"mis turnos\" para ver los que ya tenés.", []);
    }
}
