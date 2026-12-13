namespace LARGA.Dispatch.Services;

public record FareEstimate(decimal Total, string Note);

/// <summary>
/// Combines the data from the other integrations into one price:
/// route distance and duration (OSRM), +10% on a public holiday (Nager.Date), +10% when raining (Open-Meteo).
/// Rates are typical Philippine taxi rates: flag-down 45, 13.50 per km, 2.00 per minute.
/// </summary>
public static class FareCalculator
{
    private const decimal FlagDown = 45m;
    private const decimal PerKm = 13.5m;
    private const decimal PerMinute = 2m;
    private const decimal Surcharge = 1.10m;

    /// <summary>The surcharges multiply, so rain on a holiday is +21%, not +20%.</summary>
    public static int SurchargePercent(bool isHoliday, bool isRaining) =>
        (int)Math.Round(((isHoliday ? Surcharge : 1m) * (isRaining ? Surcharge : 1m) - 1m) * 100m);

    public static FareEstimate Calculate(double distanceKm, double durationMin, string? holidayName, bool isRaining)
    {
        decimal fare = FlagDown + (decimal)distanceKm * PerKm + (decimal)durationMin * PerMinute;
        List<string> notes = new();

        if (holidayName is not null)
        {
            fare *= Surcharge;
            notes.Add($"+10% holiday ({holidayName})");
        }

        if (isRaining)
        {
            fare *= Surcharge;
            notes.Add("+10% rain");
        }

        return new FareEstimate(Math.Round(fare, 0), string.Join(", ", notes));
    }
}
