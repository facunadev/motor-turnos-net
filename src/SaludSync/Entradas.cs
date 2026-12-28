using System.Text.RegularExpressions;
using MotorTurnos;

namespace SaludSync;

// Los datos que acepta la API. Lo que falta o es de otro tipo se rechaza al leer el JSON;
// EsValido revisa los valores.

public sealed record EntradaIngreso(string Documento, string Pin) : IValidable
{
    public bool EsValido() => Reglas.Documento().IsMatch(Documento) && Reglas.Pin().IsMatch(Pin);
}

public sealed record EntradaReserva(int CupoId, Origen Origen = Origen.Web) : IValidable
{
    // "lista_espera" se salta el turno apartado: solo la usa el motor al aceptar una oferta.
    public bool EsValido() => CupoId > 0 && Origen is Origen.Web or Origen.Asistente;
}

public sealed record EntradaEspera(string ServicioId, Franja Franja = Franja.Cualquiera);

public sealed record EntradaChat(string Texto, Guid? Consulta = null);

public sealed record EntradaDetener(Guid Consulta);

/// <param name="Imagen">Viaja como texto en base64.</param>
public sealed record EntradaOrden(Plan Plan, byte[] Imagen);

public sealed record EntradaResolucion(bool Aprobar, DatosOrden Datos, string Motivo = "") : IValidable
{
    public bool EsValido() => Datos.EsValido() && Motivo.Trim().Length <= 300;
}

public sealed record EntradaUsuario(string Documento, string Nombre, Rol Rol, string Pin) : IValidable
{
    public bool EsValido() => Reglas.Documento().IsMatch(Documento) && Reglas.EsNombre(Nombre) && Reglas.Pin().IsMatch(Pin);
}

public sealed record EntradaCambiosUsuario(string Nombre, Rol Rol, string? Pin = null) : IValidable
{
    public bool EsValido() => Reglas.EsNombre(Nombre) && (Pin is null || Reglas.Pin().IsMatch(Pin));
}

public sealed record EntradaProfesional(string Nombre, string Lugar, string ServicioId, List<Bloque> Agenda) : IValidable
{
    public bool EsValido() => Reglas.EsNombre(Nombre) && Reglas.EsNombre(Lugar) && Agenda.Count is >= 1 and <= 5 && Agenda.All(b =>
        b.Dias.Count is >= 1 and <= 7 && b.Dias.All(d => d is >= 0 and <= 6) && Reglas.Hora().IsMatch(b.Desde) && Reglas.Hora().IsMatch(b.Hasta));
}

public sealed record EntradaCambiosProfesional(string Nombre, string Lugar) : IValidable
{
    public bool EsValido() => Reglas.EsNombre(Nombre) && Reglas.EsNombre(Lugar);
}

public sealed record EntradaBaja(bool Confirmar = false);

internal static partial class Reglas
{
    [GeneratedRegex(@"\A[0-9]{6,10}\z")]
    public static partial Regex Documento();

    [GeneratedRegex(@"\A[0-9]{4,8}\z")]
    public static partial Regex Pin();

    [GeneratedRegex(@"\A([01][0-9]|2[0-3]):[0-5][0-9]\z")]
    public static partial Regex Hora();

    public static bool EsNombre(string texto) => texto.Trim().Length is >= 2 and <= 80;
}
