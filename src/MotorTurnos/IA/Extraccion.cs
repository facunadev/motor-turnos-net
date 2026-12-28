using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace MotorTurnos.IA;

public sealed record PedidoExtraccion(string Operacion, string Instrucciones, byte[] Imagen, string Tipo, JsonNode Esquema);

public static partial class Extraccion
{
    [GeneratedRegex(@"\A\s*```(?:json)?|```\s*\z")]
    private static partial Regex BloqueDeCodigo();

    /// <summary>
    /// Lee una imagen y devuelve datos con la forma pedida, o falla.
    /// La respuesta se valida siempre: pedirle un formato al modelo no lo garantiza.
    /// </summary>
    public static async Task<T> ExtraerDeImagenAsync<T>(
        this ControlIA ia, IProveedorIA? proveedor, LimitesIA limites, PedidoExtraccion pedido) where T : IValidable
    {
        if (proveedor is null) throw new IANoDisponible("Sin modelo configurado");
        var direccion = $"data:{pedido.Tipo};base64,{Convert.ToBase64String(pedido.Imagen)}";
        var r = await ia.CompletarAsync(proveedor, limites, pedido.Operacion, new PedidoIA(
            [
                new { role = "system", content = pedido.Instrucciones },
                new { role = "user", content = new[] { new { type = "image_url", image_url = new { url = direccion } } } },
            ],
            Esquema: pedido.Esquema));
        try
        {
            // Algunos modelos envuelven el JSON en un bloque de código.
            return Json.LeerValido<T>(BloqueDeCodigo().Replace(r.Texto, ""));
        }
        catch (JsonException e)
        {
            throw new IANoDisponible("El modelo devolvió datos con otro formato", e);
        }
    }
}
