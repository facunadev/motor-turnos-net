using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MotorTurnos;

public sealed record DatosFirmados(JsonObject Datos, bool Vencido);

public static class Firma
{
    /// <summary>Firma un dato con HMAC-SHA256: cualquiera puede leerlo, nadie puede alterarlo.</summary>
    public static string Firmar(string uso, string clave, int valor, DateTime venceEn, string secreto)
    {
        var datos = new JsonObject { [clave] = valor, ["exp"] = new DateTimeOffset(venceEn).ToUnixTimeMilliseconds() };
        var cuerpo = Base64Url.EncodeToString(Encoding.UTF8.GetBytes(datos.ToJsonString()));
        return $"{cuerpo}.{Hmac(uso, cuerpo, secreto)}";
    }

    /// <summary>Devuelve los datos solo si la firma es válida. Avisa si ya venció.</summary>
    public static DatosFirmados? Verificar(string uso, string token, string secreto, DateTime ahora)
    {
        var partes = token.Split('.');
        if (partes is not [{ Length: > 0 } cuerpo, { Length: > 0 } firma]) return null;
        var esperada = Encoding.UTF8.GetBytes(Hmac(uso, cuerpo, secreto));
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(firma), esperada)) return null;
        var datos = JsonSerializer.Deserialize<JsonObject>(Base64Url.DecodeFromChars(cuerpo))!;
        return new(datos, (long)datos["exp"]! <= new DateTimeOffset(ahora).ToUnixTimeMilliseconds());
    }

    // El "uso" impide que un enlace de oferta sirva como sesión, o al revés.
    private static string Hmac(string uso, string cuerpo, string secreto) =>
        Base64Url.EncodeToString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secreto), Encoding.UTF8.GetBytes($"{uso}\n{cuerpo}")));
}

/// <summary>
/// Guarda los PIN con PBKDF2, que viene incluido en .NET. Es lento a propósito, para
/// que probar combinaciones sobre una base robada cueste caro.
/// </summary>
public static class Pin
{
    private const string Metodo = "pbkdf2-sha256";
    /// <summary>Cantidad que recomienda OWASP para PBKDF2 con SHA-256.</summary>
    private const int Vueltas = 600_000;

    public static string Hashear(string pin)
    {
        var sal = RandomNumberGenerator.GetBytes(16);
        return $"{Metodo}:{Vueltas}:{Convert.ToHexString(sal)}:{Convert.ToHexString(Derivar(pin, sal, Vueltas))}";
    }

    public static bool Correcto(string pin, string guardado) =>
        guardado.Split(':') is [Metodo, var vueltas, var sal, var hash]
        && CryptographicOperations.FixedTimeEquals(Derivar(pin, Convert.FromHexString(sal), int.Parse(vueltas)), Convert.FromHexString(hash));

    private static byte[] Derivar(string pin, byte[] sal, int vueltas) =>
        Rfc2898DeriveBytes.Pbkdf2(pin, sal, vueltas, HashAlgorithmName.SHA256, 32);
}
