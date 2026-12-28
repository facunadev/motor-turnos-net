using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace MotorTurnos.IA;

public sealed record OpcionesRecuperacion
{
    /// <summary>null = busca solo por palabras.</summary>
    public IProveedorEmbeddings? Embeddings { get; init; }
    /// <summary>Parecido mínimo (de 0 a 1) para considerar un texto. Depende del modelo: se elige midiendo.</summary>
    public double Umbral { get; init; } = 0.5;
    public LimitesIA Limites { get; init; } = new();
}

/// <summary>La "R" de RAG: encuentra los textos propios que responden una consulta.</summary>
public sealed partial class Recuperacion(Contexto ctx, ControlIA ia)
{
    /// <summary>Valor habitual de RRF: evita que el primer puesto de una lista pese demasiado.</summary>
    private const int K = 60;

    /// <summary>Vectores ya leídos o calculados por este proceso.</summary>
    private readonly ConcurrentDictionary<string, float[]> _memoria = new();

    [GeneratedRegex("nomic-embed", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Nomic();

    [GeneratedRegex("embeddinggemma|gemini-embedding-2", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Gemma();

    /// <summary>
    /// Varios modelos se entrenaron con una marca que distingue la pregunta del texto
    /// donde se busca, y sin ella encuentran peor.
    /// </summary>
    public static string PrepararTexto(string modelo, bool esConsulta, string texto)
    {
        if (Nomic().IsMatch(modelo)) return $"{(esConsulta ? "search_query" : "search_document")}: {texto}";
        if (Gemma().IsMatch(modelo)) return esConsulta ? $"task: search result | query: {texto}" : $"title: none | text: {texto}";
        return texto;
    }

    /// <summary>Coseno del ángulo entre dos vectores: 1 es la misma dirección, 0 es sin relación.</summary>
    public static double Similitud(float[] a, float[] b)
    {
        if (a.Length != b.Length) throw new ArgumentException("Los vectores son de modelos distintos");
        double producto = 0, na = 0, nb = 0;
        for (var i = 0; i < a.Length; i++)
        {
            producto += (double)a[i] * b[i];
            na += (double)a[i] * a[i];
            nb += (double)b[i] * b[i];
        }
        return na > 0 && nb > 0 ? producto / Math.Sqrt(na * nb) : 0;
    }

    private sealed class FilaVector
    {
        public string Huella { get; init; } = "";
        public string Vector { get; init; } = "";
    }

    /// <summary>Devuelve el vector de cada documento y calcula solo los que faltan o cambiaron.</summary>
    private async Task<List<(Documento Documento, float[] Vector)>> VectoresAsync(
        IProveedorEmbeddings embeddings, LimitesIA limites, CancellationToken detener)
    {
        var docs = ctx.Config.Conocimiento.Select(d =>
        {
            var texto = PrepararTexto(embeddings.Modelo, esConsulta: false, $"{d.Titulo}\n{d.Texto}");
            var huella = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(texto)));
            return (Documento: d, Texto: texto, Huella: huella, Clave: $"{embeddings.Modelo}:{huella}");
        }).ToList();

        if (docs.Any(d => !_memoria.ContainsKey(d.Clave)))
        {
            var guardados = await ctx.Db.ListarAsync<FilaVector>(
                "select huella, vector from turnos.vectores where negocio_id = @negocio and modelo = @modelo",
                new { negocio = ctx.Config.Id, modelo = embeddings.Modelo });
            foreach (var g in guardados) _memoria[$"{embeddings.Modelo}:{g.Huella}"] = Json.Leer<float[]>(g.Vector);
        }
        var faltan = docs.Where(d => !_memoria.ContainsKey(d.Clave)).ToList();
        if (faltan.Count > 0)
        {
            var vectores = await ia.VectorizarAsync(embeddings, limites, "indexar_textos", faltan.ConvertAll(d => d.Texto), detener);
            foreach (var (d, vector) in faltan.Zip(vectores))
            {
                await ctx.Db.EjecutarAsync(
                    """
                    insert into turnos.vectores (negocio_id, documento_id, modelo, huella, vector)
                    values (@negocio, @documento, @modelo, @huella, @vector::jsonb)
                    on conflict (negocio_id, documento_id, modelo) do update set huella = excluded.huella, vector = excluded.vector
                    """,
                    new { negocio = ctx.Config.Id, documento = d.Documento.Id, modelo = embeddings.Modelo, huella = d.Huella, vector = Json.Escribir(vector) });
                _memoria[d.Clave] = vector;
            }
        }
        return docs.ConvertAll(d => (d.Documento, _memoria[d.Clave]));
    }

    /// <summary>Todos los documentos con su parecido a la consulta, del más al menos parecido.</summary>
    public async Task<List<(Documento Documento, double Parecido)>> OrdenarPorSignificadoAsync(
        IProveedorEmbeddings embeddings, string consulta, LimitesIA limites, CancellationToken detener = default)
    {
        var documentos = await VectoresAsync(embeddings, limites, detener);
        var texto = PrepararTexto(embeddings.Modelo, esConsulta: true, consulta);
        var buscado = (await ia.VectorizarAsync(embeddings, limites, "buscar_textos", [texto], detener))[0];
        return [.. documentos.Select(d => (d.Documento, Parecido: Similitud(buscado, d.Vector))).OrderByDescending(x => x.Parecido)];
    }

    /// <summary>
    /// Combina dos búsquedas. Por palabras acierta con nombres exactos ("Plan Verde");
    /// por significado, cuando se pregunta con otras palabras ("¿puedo desayunar antes?").
    /// Los puestos en cada lista se suman con Reciprocal Rank Fusion (RRF).
    ///
    /// Los vectores se comparan en memoria: con decenas de textos es inmediato. Con miles
    /// convendría pgvector, cambiando solo este archivo.
    /// </summary>
    public async Task<List<Documento>> BuscarAsync(
        OpcionesRecuperacion opciones, string consulta, int maximo = 3, CancellationToken detener = default)
    {
        var docs = ctx.Config.Conocimiento;
        var porPalabras = Conocimiento.Buscar(docs, consulta, docs.Count);
        if (opciones.Embeddings is null) return [.. porPalabras.Take(maximo)];

        List<Documento> porSignificado;
        try
        {
            var ordenados = await OrdenarPorSignificadoAsync(opciones.Embeddings, consulta, opciones.Limites, detener);
            porSignificado = [.. ordenados.Where(x => x.Parecido >= opciones.Umbral).Select(x => x.Documento)];
        }
        catch (IANoDisponible)
        {
            // Si el servicio de embeddings falla, la búsqueda por palabras alcanza para seguir.
            return [.. porPalabras.Take(maximo)];
        }
        return [.. new[] { porPalabras, porSignificado }
            .SelectMany(lista => lista.Select((d, i) => (Documento: d, Puntos: 1.0 / (K + i + 1))))
            .GroupBy(x => x.Documento.Id)
            .OrderByDescending(g => g.Sum(x => x.Puntos))
            .Take(maximo)
            .Select(g => g.First().Documento)];
    }
}
