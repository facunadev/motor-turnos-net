namespace MotorTurnos.Pruebas;

/// <summary>Un reloj que solo avanza cuando la prueba lo pide.</summary>
public sealed class RelojFijo(DateTime inicio) : TimeProvider
{
    public DateTime Hora { get; set; } = inicio;
    public override DateTimeOffset GetUtcNow() => new(Hora);
}
