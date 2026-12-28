using System.Text.RegularExpressions;

namespace MotorTurnos.IA;

public static partial class Privacidad
{
    [GeneratedRegex(@"[\w.+-]+@[\w-]+(\.[\w-]+)+")]
    private static partial Regex Email();

    // Documentos, teléfonos y números de afiliado: 7 dígitos o más, con o sin separadores.
    [GeneratedRegex(@"\+?\(?[0-9](?:[\s().-]{0,2}[0-9]){6,}")]
    private static partial Regex Numero();

    [GeneratedRegex(@"\A[0-9]{4}-[0-9]{2}-[0-9]{2}\z")]
    private static partial Regex Fecha();

    /// <summary>
    /// Saca los datos que identifican a la persona antes de mandar un texto a un
    /// proveedor externo. El modelo no los necesita: la identidad sale de la sesión.
    /// </summary>
    public static string Anonimizar(string texto, string nombre)
    {
        var r = Email().Replace(texto, "[EMAIL]");
        // Las fechas como 2027-01-05 se conservan.
        r = Numero().Replace(r, m => Fecha().IsMatch(m.Value) ? m.Value : "[NÚMERO]");
        var partes = nombre.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Where(p => p.Length > 2);
        foreach (var p in partes.Prepend(nombre))
        {
            r = Regex.Replace(r, $@"(?<!\p{{L}}){Regex.Escape(p)}(?!\p{{L}})", "[NOMBRE]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }
        return r;
    }
}
