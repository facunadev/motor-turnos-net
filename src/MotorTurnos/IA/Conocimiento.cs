using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MotorTurnos.IA;

public static partial class Conocimiento
{
    private static readonly HashSet<string> Vacias = [..
        ("a al algo ante con como cual cuando de del desde donde el ella en es esta este esto hay la las lo los me mi mis "
        + "necesito no o para pero por puedo que quiero se ser si sin sobre su sus te tengo tiene tu un una y ya").Split(' ')];

    [GeneratedRegex("[a-z0-9]+")]
    private static partial Regex Palabra();

    /// <summary>Minúsculas y sin tildes.</summary>
    public static string Normalizar(string texto) => string.Concat(
        texto.ToLowerInvariant().Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark));

    /// <summary>Palabras con peso, recortadas para que "cancelar" y "cancelación" coincidan.</summary>
    private static HashSet<string> Raices(string texto) => [..
        Palabra().Matches(Normalizar(texto)).Select(m => m.Value)
            .Where(p => p.Length > 1 && !Vacias.Contains(p))
            .Select(p => p.Length > 5 ? p[..5] : p)];

    /// <summary>Búsqueda por palabras: puntúa más las raras (idf). No necesita ningún modelo.</summary>
    public static List<Documento> Buscar(IReadOnlyList<Documento> documentos, string consulta, int maximo = 3)
    {
        var indice = documentos.Select(d => (Doc: d, Titulo: Raices(d.Titulo), Texto: Raices(d.Texto))).ToList();
        var rarezas = Raices(consulta)
            .Select(p => (Palabra: p, Frecuencia: indice.Count(x => x.Titulo.Contains(p) || x.Texto.Contains(p))))
            .Where(x => x.Frecuencia > 0)
            .Select(x => (x.Palabra, Rareza: Math.Log(1 + (double)documentos.Count / x.Frecuencia)))
            .ToList();
        // OrderByDescending conserva el orden original entre los que empatan.
        return [.. indice
            .Select(x => (x.Doc, Puntos: rarezas.Sum(r => x.Titulo.Contains(r.Palabra) ? 2 * r.Rareza : x.Texto.Contains(r.Palabra) ? r.Rareza : 0)))
            .Where(x => x.Puntos > 0)
            .OrderByDescending(x => x.Puntos)
            .Take(maximo)
            .Select(x => x.Doc)];
    }
}
