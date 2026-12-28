using System.Security.Cryptography;
using System.Text;
using MotorTurnos;

namespace SaludSync;

/// <summary>La persona que hizo el pedido. Las rutas la reciben como un parámetro más.</summary>
public sealed record Sesion(Persona Persona)
{
    public const string Cookie = "sesion";
    public const int Horas = 8;

    public int Id => Persona.Id;

    public static ValueTask<Sesion?> BindAsync(HttpContext http) => ValueTask.FromResult((Sesion?)http.Items[typeof(Sesion)]);
}

/// <summary>Marca las rutas que se pueden usar sin ingresar. Todas las demás exigen sesión.</summary>
public sealed class Publico;

/// <summary>Marca las rutas reservadas a ciertos roles.</summary>
public sealed record Requiere(string Mensaje, params Rol[] Roles);

public static class Acceso
{
    public static readonly Requiere Pacientes = new("Esta acción es para pacientes.", Rol.Cliente);
    public static readonly Requiere Equipo = new("Esta sección es solo para el equipo.", Rol.Equipo, Rol.Admin);
    public static readonly Requiere Administracion = new("Esta sección es solo para Administración.", Rol.Admin);

    /// <summary>
    /// Controla la sesión y el rol antes de leer el cuerpo del pedido. Una ruta nueva
    /// queda protegida aunque quien la escriba se olvide de marcarla.
    /// </summary>
    public static async Task ControlarAsync(HttpContext http, RequestDelegate siguiente)
    {
        var marcas = http.GetEndpoint()?.Metadata;
        if (marcas is not null && marcas.GetMetadata<Publico>() is null)
        {
            var motor = http.RequestServices.GetRequiredService<Motor>();
            var persona = await PersonaActualAsync(http, motor) ?? throw new ErrorTurnos("sin_sesion", "Ingresá para continuar.", 401);
            await motor.Limites.ControlarAsync($"uso:{persona.Id}:{http.ClaveIp(motor)}", 120, 60);
            foreach (var r in marcas.GetOrderedMetadata<Requiere>())
            {
                if (!r.Roles.Contains(persona.Rol)) throw new ErrorTurnos("sin_permiso", r.Mensaje, 403);
            }
            http.Items[typeof(Sesion)] = new Sesion(persona);
        }
        await siguiente(http);
    }

    public static async Task<Persona?> PersonaActualAsync(HttpContext http, Motor motor)
    {
        var ctx = motor.Contexto;
        var v = Firma.Verificar("sesion", http.Request.Cookies[Sesion.Cookie] ?? "", ctx.Secreto, ctx.Ahora);
        return v is { Vencido: false } ? await motor.Personas.BuscarAsync((int)v.Datos["persona"]!) : null;
    }

    /// <summary>En los límites se guarda un código derivado de la IP, no la IP.</summary>
    public static string ClaveIp(this HttpContext http, Motor motor)
    {
        var ip = http.Connection.RemoteIpAddress?.ToString() ?? "desconocida";
        var codigo = HMACSHA256.HashData(Encoding.UTF8.GetBytes(motor.Contexto.Secreto), Encoding.UTF8.GetBytes(ip));
        return $"ip:{Convert.ToHexStringLower(codigo)[..24]}";
    }
}
