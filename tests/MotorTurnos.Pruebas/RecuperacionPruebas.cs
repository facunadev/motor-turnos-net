using MotorTurnos.IA;
using static MotorTurnos.Pruebas.Escenario;

namespace MotorTurnos.Pruebas;

public class RecuperacionPruebas
{
    /// <summary>Vectores a mano: [clima, dinero]. Alcanza para probar la mecánica sin un modelo.</summary>
    private sealed class Falso : IProveedorEmbeddings
    {
        public string Modelo => "falso";
        public List<int> Pedidos { get; } = [];
        public bool Caido { get; set; }

        public Task<(float[][] Vectores, int Tokens)> VectorizarAsync(IReadOnlyList<string> textos, CancellationToken cancelar)
        {
            Pedidos.Add(textos.Count);
            if (Caido) throw new InvalidOperationException("caído");
            return Task.FromResult((textos.Select(t => new[] { Valor(t, "llueve", "tormenta"), Valor(t, "pag", "plata") }).ToArray(), 5));
        }

        private static float Valor(string texto, params string[] palabras) =>
            palabras.Any(p => texto.Contains(p, StringComparison.OrdinalIgnoreCase)) ? 1 : 0.1f;
    }

    [Fact]
    public async Task EncuentraPorSignificadoIndexaUnaSolaVezYSiFallaSiguePorPalabras()
    {
        await using var e = await CrearAsync(0);
        var falso = new Falso();
        async Task<string[]> Buscar(Motor motor, string consulta, IProveedorEmbeddings? embeddings) =>
            [.. (await motor.Recuperacion.BuscarAsync(new() { Embeddings = embeddings, Umbral = 0.8 }, consulta)).Select(d => d.Id)];

        // Ninguna palabra coincide con el texto sobre la lluvia.
        Assert.Empty(await Buscar(e.Motor, "tormenta", null));
        Assert.Equal(["lluvia"], await Buscar(e.Motor, "tormenta", falso));
        Assert.Equal(["pagos"], await Buscar(e.Motor, "plata", falso));
        Assert.Equal([2, 1, 1], falso.Pedidos);
        Assert.Equal(2, await e.Db.PrimeroAsync<int>("select count(*)::int from turnos.vectores"));
        Assert.Equal(2, await e.Db.PrimeroAsync<int>("select count(*)::int from turnos.ia_registros where operacion = 'buscar_textos'"));

        // Otra copia del servidor aprovecha los vectores guardados, y si cambia un texto recalcula solo ese.
        var cambiado = Cancha with { Conocimiento = [Cancha.Conocimiento[0], Cancha.Conocimiento[1] with { Texto = "Se paga con QR." }] };
        var otra = new Motor(e.Motor.Contexto with { Config = cambiado });
        await Buscar(otra, "plata", falso);
        Assert.Equal([1, 1], falso.Pedidos.Skip(3));

        falso.Caido = true;
        Assert.Equal(["lluvia"], await Buscar(otra, "llueve", falso));
    }

    [Fact]
    public void LaBusquedaPorPalabrasEncuentraPorRaizYDescartaLoAjeno()
    {
        Assert.Equal("lluvia", Conocimiento.Buscar(Cancha.Conocimiento, "¿qué pasa si está lloviendo o llueve?")[0].Id);
        Assert.Empty(Conocimiento.Buscar(Cancha.Conocimiento, "astronomía"));
    }

    [Fact]
    public void AgregaLaMarcaQueEsperaCadaModelo()
    {
        Assert.Equal("search_query: hola", Recuperacion.PrepararTexto("nomic-embed-text:latest", esConsulta: true, "hola"));
        Assert.Equal("search_document: hola", Recuperacion.PrepararTexto("nomic-embed-text:latest", esConsulta: false, "hola"));
        Assert.Equal("hola", Recuperacion.PrepararTexto("otro", esConsulta: true, "hola"));
    }

    [Fact]
    public void Similitud()
    {
        Assert.Equal(1, Recuperacion.Similitud([1, 0], [2, 0]));
        Assert.Equal(0, Recuperacion.Similitud([1, 0], [0, 3]));
        Assert.Throws<ArgumentException>(() => Recuperacion.Similitud([1], [1, 2]));
    }
}
