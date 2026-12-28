using System.Globalization;

namespace MotorTurnos;

public static class Fechas
{
    private static readonly CultureInfo Argentina = CultureInfo.GetCultureInfo("es-AR");

    private static TimeZoneInfo Zona(string id) => TimeZoneInfo.FindSystemTimeZoneById(id);

    /// <summary>Fecha local de un instante en una zona horaria.</summary>
    public static DateOnly Local(DateTime instante, string zona) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(instante, Zona(zona)));

    /// <summary>Convierte una fecha y hora locales en un instante exacto.</summary>
    public static DateTime AInstante(DateOnly fecha, string hora, string zona)
    {
        var local = fecha.ToDateTime(TimeOnly.ParseExact(hora, "HH:mm", CultureInfo.InvariantCulture));
        // GetUtcOffset también resuelve las horas que no existen por un cambio de horario.
        return DateTime.SpecifyKind(local - Zona(zona).GetUtcOffset(local), DateTimeKind.Utc);
    }

    /// <summary>"lunes 5 de enero, 10:30"</summary>
    public static string Legible(DateTime instante, string zona) =>
        TimeZoneInfo.ConvertTimeFromUtc(instante, Zona(zona)).ToString("dddd d 'de' MMMM, HH:mm", Argentina);

    /// <summary>"10:30"</summary>
    public static string HoraLegible(DateTime instante, string zona) =>
        TimeZoneInfo.ConvertTimeFromUtc(instante, Zona(zona)).ToString("HH:mm", Argentina);
}
