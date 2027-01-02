namespace Lidessa.Api.Services;

// "Hoy" en Colombia (UTC-5 todo el año). Con la fecha UTC, lo que se guardaba
// después de las 7 p. m. quedaba con la fecha del día siguiente.
public static class ColombiaTime
{
    public static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-5));
}
