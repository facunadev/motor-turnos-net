using System.Text.Json;

namespace MotorTurnos.IA;

/// <summary>
/// Lo que el modelo puede pedir. Todas las herramientas son de lectura: puede buscar y
/// proponer, pero reservar o cancelar solo ocurre si la persona toca el botón. Aunque
/// alguien logre manipular al modelo, no hay ninguna acción peligrosa para ejecutar.
/// </summary>
internal sealed class Herramientas(Contexto ctx, Agenda agenda, Reservas reservas, Recuperacion recuperacion)
{
    private sealed record ArgsBuscarTurnos(string Servicio, DateOnly? Desde = null, DateOnly? Hasta = null, Franja? Franja = null);
    private sealed record ArgsEspera(string Servicio, Franja? Franja = null);
    private sealed record ArgsInformacion(string Consulta) : IValidable
    {
        public bool EsValido() => Consulta.Length <= 300;
    }

    /// <param name="Datos">Lo que recibe el modelo.</param>
    /// <param name="Tarjeta">Lo que ve la persona.</param>
    public sealed record Resultado(object Datos, Tarjeta? Tarjeta = null);

    public IReadOnlyList<object> Definir()
    {
        var servicios = ctx.Config.Servicios;
        var servicio = new { type = "string", @enum = servicios.Select(s => s.Id), description = string.Join("; ", servicios.Select(s => $"{s.Id}: {s.Nombre}")) };
        var franja = new { type = "string", @enum = new[] { "manana", "tarde", "cualquiera" }, description = "manana es antes de las 13" };
        return [
            Una("buscar_turnos", "Busca horarios libres y se los muestra a la persona con un botón para reservar cada uno.",
                new { servicio, desde = Fecha("Primer día"), hasta = Fecha("Último día"), franja }, "servicio"),
            Una("mis_turnos", "Muestra los turnos ya reservados de la persona, con un botón para cancelar cada uno.", new { }),
            Una("ofrecer_lista_de_espera", "Muestra un botón para anotarse en la lista de espera de un servicio.", new { servicio, franja }, "servicio"),
            Una("buscar_informacion", $"Busca en la información oficial de {ctx.Config.Nombre}: requisitos, coberturas, preparación, reglas, pagos.",
                new { consulta = new { type = "string" } }, "consulta"),
        ];

        static object Fecha(string descripcion) => new { type = "string", description = $"{descripcion}, formato AAAA-MM-DD" };
        static object Una(string name, string description, object properties, params string[] required) =>
            new { type = "function", function = new { name, description, parameters = new { type = "object", properties, required } } };
    }

    public async Task<Resultado> EjecutarAsync(OpcionesRecuperacion opciones, Persona persona, LlamadaIA llamada, CancellationToken detener)
    {
        // Los argumentos los escribió el modelo: se validan como cualquier entrada externa.
        var argumentos = string.IsNullOrEmpty(llamada.Argumentos) ? "{}" : llamada.Argumentos;
        try
        {
            switch (llamada.Nombre)
            {
                case "buscar_turnos":
                    {
                        var a = Json.Leer<ArgsBuscarTurnos>(argumentos);
                        var cupos = await ProximosAsync(new(a.Servicio, a.Desde, a.Hasta, a.Franja ?? Franja.Cualquiera));
                        return new(
                            new { encontrados = cupos.Count, horarios = cupos.Select(c => new { cuando = ctx.Legible(c.Inicio), con = c.Recurso, lugar = c.Lugar }) },
                            cupos.Count > 0 ? new TarjetaCupos(cupos) : null);
                    }
                case "mis_turnos":
                    {
                        var turnos = await reservas.DePersonaAsync(persona.Id);
                        return new(
                            new { turnos = turnos.Select(r => new { servicio = r.Servicio, cuando = ctx.Legible(r.Inicio), con = r.Recurso, estado = r.Estado, se_puede_cancelar = r.Cancelable }) },
                            turnos.Count > 0 ? new TarjetaReservas(turnos) : null);
                    }
                case "ofrecer_lista_de_espera":
                    {
                        var a = Json.Leer<ArgsEspera>(argumentos);
                        ctx.Config.ExigirServicio(a.Servicio);
                        return new(new { boton_mostrado = true }, Espera(a.Servicio, a.Franja ?? Franja.Cualquiera));
                    }
                case "buscar_informacion":
                    {
                        var a = Json.LeerValido<ArgsInformacion>(argumentos);
                        var docs = await recuperacion.BuscarAsync(opciones, a.Consulta, detener: detener);
                        return new(
                            new { resultados = docs.Select(d => new { titulo = d.Titulo, texto = d.Texto }) },
                            docs.Count > 0 ? new TarjetaFuentes(docs.ConvertAll(d => new Fuente(d.Id, d.Titulo))) : null);
                    }
                default:
                    return new(new { error = "Herramienta inexistente" });
            }
        }
        // El modelo recibe el error y puede corregirse en la vuelta siguiente.
        catch (ErrorTurnos e)
        {
            return new(new { error = e.Message });
        }
        catch (JsonException)
        {
            return new(new { error = "Argumentos inválidos" });
        }
    }

    public TarjetaEspera Espera(string servicioId, Franja franja) => new(servicioId, ctx.Config.NombreServicio(servicioId), franja);

    /// <summary>Hasta seis horarios y dos por día, para mostrar opciones distintas y no todas de la misma mañana.</summary>
    public async Task<List<Cupo>> ProximosAsync(FiltroCupos filtro)
    {
        var cupos = await agenda.BuscarAsync(filtro);
        return [.. cupos.GroupBy(c => Fechas.Local(c.Inicio, ctx.Config.ZonaHoraria)).SelectMany(dia => dia.Take(2)).Take(6)];
    }
}
