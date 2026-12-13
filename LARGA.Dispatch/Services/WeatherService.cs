using System.Text.Json.Serialization;
using Microsoft.Extensions.Caching.Memory;

namespace LARGA.Dispatch.Services;

/// <summary>Current weather shown on the dashboard. Source is the service that answered.</summary>
public record WeatherSnapshot(double TemperatureC, string Condition, double WindKph, string Source)
{
    /// <summary>True for the conditions that add the rain surcharge to fares.</summary>
    public bool IsRaining => Condition is "Rain" or "Rain showers" or "Thunderstorm";
}

/// <summary>
/// Integration 3 - current weather, from two free services that need no API key:
///   1. Open-Meteo (https://open-meteo.com)
///      GET /v1/forecast?latitude=..&amp;longitude=..&amp;current=temperature_2m,weather_code,wind_speed_10m
///   2. MET Norway (https://api.met.no), the backup for when Open-Meteo fails
///      GET /weatherapi/locationforecast/2.0/compact?lat=..&amp;lon=..
/// Returns null when both fail, so the dashboard and bookings still work without weather.
/// </summary>
public class WeatherService(HttpClient http, IConfiguration config, IMemoryCache cache, ILogger<WeatherService> logger)
{
    private const string CacheKey = "current-weather";

    // Defaults to Cebu City; override with Weather:Latitude / Weather:Longitude.
    private readonly string _lat = config["Weather:Latitude"] ?? "10.3157";
    private readonly string _lon = config["Weather:Longitude"] ?? "123.8854";

    public async Task<WeatherSnapshot?> GetCurrentAsync()
    {
        if (cache.TryGetValue(CacheKey, out WeatherSnapshot? saved)) return saved;

        WeatherSnapshot? weather = await TryAsync("Open-Meteo", GetOpenMeteoAsync)
                                   ?? await TryAsync("MET Norway", GetMetNorwayAsync);

        // Weather changes slowly, so one answer is reused for 10 minutes to stay within the free limits.
        if (weather is not null) cache.Set(CacheKey, weather, TimeSpan.FromMinutes(10));
        return weather;
    }

    private async Task<WeatherSnapshot?> TryAsync(string source, Func<Task<WeatherSnapshot?>> get)
    {
        try
        {
            WeatherSnapshot? weather = await get();
            if (weather is null) logger.LogWarning("{Source} returned no current weather", source);
            return weather;
        }
        catch (Exception ex)
        {
            logger.LogWarning("{Source} failed: {Reason}", source, ex.Message);
            return null;
        }
    }

    private async Task<WeatherSnapshot?> GetOpenMeteoAsync()
    {
        OpenMeteoResponse? res = await http.GetFromJsonAsync<OpenMeteoResponse>(
            $"https://api.open-meteo.com/v1/forecast?latitude={_lat}&longitude={_lon}" +
            "&current=temperature_2m,weather_code,wind_speed_10m&timezone=Asia%2FManila");
        if (res?.Current is null) return null;

        return new WeatherSnapshot(
            res.Current.Temperature, DescribeCode(res.Current.WeatherCode), res.Current.WindSpeed, "Open-Meteo");
    }

    private async Task<WeatherSnapshot?> GetMetNorwayAsync()
    {
        MetResponse? res = await http.GetFromJsonAsync<MetResponse>(
            $"https://api.met.no/weatherapi/locationforecast/2.0/compact?lat={_lat}&lon={_lon}");

        // An hourly forecast, oldest first: use the hour we are in now.
        List<MetHour> hours = res?.Properties?.Timeseries ?? [];
        MetData? now = (hours.LastOrDefault(h => h.Time <= DateTimeOffset.UtcNow) ?? hours.FirstOrDefault())?.Data;
        if (now?.Instant?.Details is null) return null;

        return new WeatherSnapshot(
            now.Instant.Details.Temperature,
            DescribeSymbol(now.NextHour?.Summary?.Symbol ?? ""),
            Math.Round(now.Instant.Details.WindSpeed * 3.6, 1), // meters per second to km/h
            "MET Norway");
    }

    // WMO weather interpretation codes -> readable text (data-mapping rule).
    private static string DescribeCode(int code) => code switch
    {
        0 => "Clear",
        1 or 2 or 3 => "Cloudy",
        45 or 48 => "Fog",
        >= 51 and <= 67 => "Rain",
        >= 80 and <= 82 => "Rain showers",
        >= 95 => "Thunderstorm",
        _ => "Unknown"
    };

    // MET Norway symbols such as "lightrainshowers_day" -> the same texts as above.
    private static string DescribeSymbol(string symbol) => symbol switch
    {
        _ when symbol.Contains("thunder") => "Thunderstorm",
        _ when symbol.Contains("rainshowers") => "Rain showers",
        _ when symbol.Contains("rain") => "Rain",
        _ when symbol.StartsWith("clearsky") => "Clear",
        _ when symbol.StartsWith("fair") || symbol.Contains("cloudy") => "Cloudy",
        "fog" => "Fog",
        _ => "Unknown"
    };

    private record OpenMeteoResponse([property: JsonPropertyName("current")] OpenMeteoCurrent? Current);
    private record OpenMeteoCurrent(
        [property: JsonPropertyName("temperature_2m")] double Temperature,
        [property: JsonPropertyName("weather_code")] int WeatherCode,
        [property: JsonPropertyName("wind_speed_10m")] double WindSpeed);

    private record MetResponse([property: JsonPropertyName("properties")] MetProperties? Properties);
    private record MetProperties([property: JsonPropertyName("timeseries")] List<MetHour>? Timeseries);
    private record MetHour(
        [property: JsonPropertyName("time")] DateTimeOffset Time, [property: JsonPropertyName("data")] MetData? Data);
    private record MetData(
        [property: JsonPropertyName("instant")] MetInstant? Instant,
        [property: JsonPropertyName("next_1_hours")] MetNextHour? NextHour);
    private record MetInstant([property: JsonPropertyName("details")] MetDetails? Details);
    private record MetDetails(
        [property: JsonPropertyName("air_temperature")] double Temperature,
        [property: JsonPropertyName("wind_speed")] double WindSpeed);
    private record MetNextHour([property: JsonPropertyName("summary")] MetSummary? Summary);
    private record MetSummary([property: JsonPropertyName("symbol_code")] string? Symbol);
}
