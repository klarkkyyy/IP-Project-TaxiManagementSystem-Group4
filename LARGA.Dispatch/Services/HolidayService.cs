using System.Text.Json.Serialization;

namespace LARGA.Dispatch.Services;

/// <summary>
/// Integration 4 - Nager.Date public holidays API. Free, no key.
/// GET /api/v3/PublicHolidays/{year}/PH  returns  [ { date, localName, name } ]
/// GET /api/v3/NextPublicHolidays/PH     returns  the holidays in the next 365 days, same shape
/// </summary>
public record UpcomingHoliday(string Name, DateTime Date);

public class HolidayService(HttpClient http)
{
    /// <summary>Returns the next Philippine public holiday after the given date, or null if unavailable.</summary>
    public async Task<UpcomingHoliday?> GetNextHolidayAsync(DateTime after)
    {
        try
        {
            List<HolidayItem>? holidays = await http.GetFromJsonAsync<List<HolidayItem>>("api/v3/NextPublicHolidays/PH");

            // The list can still include today's or yesterday's holiday (the API uses UTC), so skip those.
            string afterText = after.ToString("yyyy-MM-dd");
            HolidayItem? next = holidays?
                .Where(h => string.CompareOrdinal(h.Date, afterText) > 0)
                .OrderBy(h => h.Date)
                .FirstOrDefault();

            return next is null
                ? null
                : new UpcomingHoliday(next.Name, DateTime.ParseExact(next.Date, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Next holiday lookup failed: {ex.Message}");
            return null;
        }
    }

    /// <summary>Returns the holiday's name if the date is a Philippine public holiday, otherwise null.</summary>
    public async Task<string?> GetHolidayNameAsync(DateTime date)
    {
        try
        {
            List<HolidayItem>? holidays = await http.GetFromJsonAsync<List<HolidayItem>>(
                $"api/v3/PublicHolidays/{date.Year}/PH");
            return holidays?.FirstOrDefault(h => h.Date == date.ToString("yyyy-MM-dd"))?.Name;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Holiday lookup failed: {ex.Message}");
            return null;
        }
    }

    private class HolidayItem
    {
        [JsonPropertyName("date")] public string Date { get; set; } = "";
        [JsonPropertyName("name")] public string Name { get; set; } = "";
    }
}
