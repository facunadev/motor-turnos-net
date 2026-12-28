namespace MotorTurnos;

/// <summary>Error esperable del negocio: su mensaje se le puede mostrar a la persona.</summary>
/// <param name="estado">Código HTTP que mejor lo describe.</param>
public sealed class ErrorTurnos(string codigo, string mensaje, int estado = 409) : Exception(mensaje)
{
    public string Codigo { get; } = codigo;
    public int Estado { get; } = estado;
}
