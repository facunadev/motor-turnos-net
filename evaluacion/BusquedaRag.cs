using System.Globalization;
using MotorTurnos;
using MotorTurnos.IA;
using SaludSync;

namespace Evaluacion;

/// <summary>
/// Compara la búsqueda por palabras con la búsqueda por palabras y significado.
/// Las preguntas están escritas como las haría una persona, sin copiar los textos.
/// </summary>
internal static class BusquedaRag
{
    private static readonly (string Pregunta, string Esperado)[] Preguntas =
    [
        ("¿Puedo desayunar antes de una ecografía abdominal?", "prep-ecografia"),
        ("Me van a mirar los riñones, ¿tengo que ir con la vejiga llena?", "prep-ecografia"),
        ("¿Cómo me preparo para la ecografía?", "prep-ecografia"),
        ("No voy a poder ir, ¿hasta cuándo tengo tiempo de avisar?", "cancelacion"),
        ("¿Con cuánta anticipación se cancela?", "cancelacion"),
        ("Está todo ocupado, ¿hay forma de que me llamen si alguien falta?", "lista-espera"),
        ("¿Cómo funciona la lista de espera?", "lista-espera"),
        ("¿Qué papeles presento cuando llego?", "que-llevar"),
        ("¿Tengo que mostrar el carnet de mi cobertura?", "que-llevar"),
        ("Tengo Plan Azul, ¿pago algo por una ecografía?", "plan-azul"),
        ("¿El Plan Azul cubre dermatología?", "plan-azul"),
        ("Con el Plan Verde, ¿cuánto pongo de mi bolsillo en cardiología?", "plan-verde"),
        ("¿El Plan Verde pide permiso para hacerme una eco?", "plan-verde"),
        ("No tengo obra social, ¿me atienden igual?", "sin-cobertura"),
        ("¿Aceptan débito?", "sin-cobertura"),
        ("¿Me sirve una receta de hace tres meses para el estudio?", "orden-medica"),
        ("¿Necesito que me derive un médico para ver al cardiólogo?", "orden-medica"),
        ("Mi hijo de 12 años, ¿puede ir solo?", "pediatria"),
        ("¿A qué hora abren?", "sedes"),
        ("¿Atienden los sábados?", "sedes"),
    ];

    private static readonly string[] Ajenas =
    [
        "¿Quién ganó el mundial de 2022?",
        "Recomendame una película",
        "¿Cómo hago una torta de chocolate?",
        "¿Cuánto sale un pasaje a Madrid?",
        "Escribime un poema sobre el mar",
    ];

    public static async Task<int> MedirAsync(Motor motor, ModelosIA modelos)
    {
        var textos = motor.Contexto.Config.Conocimiento;
        await CompararAsync("Por palabras", p => Task.FromResult(Conocimiento.Buscar(textos, p)));

        var opciones = modelos.Chat.Recuperacion;
        if (opciones.Embeddings is not { } embeddings)
        {
            Console.WriteLine("\nPara comparar con embeddings, completá IA_URL e IA_MODELO_EMBEDDINGS en .env");
            return 0;
        }
        var limites = new LimitesIA { Espera = TimeSpan.FromMinutes(2), ErroresPorMinuto = int.MaxValue, TokensPorDia = int.MaxValue };
        // Un error acá tiene que verse: en la app se seguiría por palabras, pero la medición sería falsa.
        var (peor, ruido) = (1.0, 0.0);
        foreach (var (pregunta, esperado) in Preguntas)
        {
            var ordenados = await motor.Recuperacion.OrdenarPorSignificadoAsync(embeddings, pregunta, limites);
            peor = Math.Min(peor, ordenados.Single(x => x.Documento.Id == esperado).Parecido);
        }
        foreach (var pregunta in Ajenas)
        {
            ruido = Math.Max(ruido, (await motor.Recuperacion.OrdenarPorSignificadoAsync(embeddings, pregunta, limites))[0].Parecido);
        }
        await CompararAsync($"Por palabras y significado ({embeddings.Modelo})", p => motor.Recuperacion.BuscarAsync(opciones with { Limites = limites }, p));
        Console.WriteLine($"\nParecido más bajo con el texto correcto: {peor:F3}. Más alto en preguntas ajenas: {ruido:F3}.");
        Console.WriteLine(peor > ruido
            // Con punto decimal, para copiarlo tal cual en .env.
            ? string.Create(CultureInfo.InvariantCulture, $"IA_UMBRAL sugerido: {(peor + ruido) / 2:F2}")
            : "Los valores se cruzan: ningún umbral separa todo. Conviene uno apenas menor que el más bajo de los correctos.");
        return 0;
    }

    private static async Task CompararAsync(string nombre, Func<string, Task<List<Documento>>> buscar)
    {
        var (primero, tres, ruido) = (0, 0, 0);
        var fallos = new List<string>();
        foreach (var (pregunta, esperado) in Preguntas)
        {
            var ids = (await buscar(pregunta)).ConvertAll(d => d.Id);
            if (ids.FirstOrDefault() == esperado) primero++;
            if (ids.Contains(esperado)) tres++;
            else fallos.Add(pregunta);
        }
        foreach (var pregunta in Ajenas) if ((await buscar(pregunta)).Count > 0) ruido++;
        Console.WriteLine($"""

            {nombre}
              Texto correcto en primer lugar: {primero} de {Preguntas.Length}
              Texto correcto entre los tres primeros: {tres} de {Preguntas.Length}
              Preguntas ajenas que trajeron algún texto: {ruido} de {Ajenas.Length}
            """);
        foreach (var f in fallos) Console.WriteLine($"  No lo encontró: {f}");
    }
}
