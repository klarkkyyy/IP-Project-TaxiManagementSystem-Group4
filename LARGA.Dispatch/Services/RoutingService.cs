using System.Text.Json.Serialization;
using static System.FormattableString;

namespace LARGA.Dispatch.Services;

/// <summary>Path is the road route as [lat, lng] points, used to draw it on the map.</summary>
public record RouteResult(double DistanceKm, double DurationMin, List<double[]> Path);

/// <summary>
/// Integration 2 - OSRM routing API (public demo server). Free, no key.
/// GET /route/v1/driving/{lng1},{lat1};{lng2},{lat2}?overview=full&amp;geometries=geojson
/// returns  { routes: [ { distance (m), duration (s), geometry: { coordinates: [[lng, lat], ...] } } ] }
/// OSRM returns the fastest driving route by road.
/// </summary>
public class RoutingService(HttpClient http)
{
    public async Task<RouteResult?> GetRouteAsync(GeoResult from, GeoResult to)
    {
        // OSRM expects longitude first, then latitude.
        string url = Invariant($"route/v1/driving/{from.Lng},{from.Lat};{to.Lng},{to.Lat}?overview=full&geometries=geojson");
        OsrmResponse? res;
        try
        {
            res = await http.GetFromJsonAsync<OsrmResponse>(url);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.BadRequest)
        {
            return null; // OSRM answers 400 "NoRoute" when no road connects the two points
        }
        OsrmRoute? route = res?.Routes?.FirstOrDefault();
        if (route is null) return null;

        // GeoJSON points are [lng, lat]; Leaflet wants [lat, lng].
        List<double[]> path = route.Geometry?.Coordinates?.Select(c => new[] { c[1], c[0] }).ToList() ?? new();

        // Meters to kilometers, seconds to minutes.
        return new RouteResult(Math.Round(route.Distance / 1000, 1), Math.Round(route.Duration / 60, 0), path);
    }

    private class OsrmResponse
    {
        [JsonPropertyName("routes")] public List<OsrmRoute>? Routes { get; set; }
    }

    private class OsrmRoute
    {
        [JsonPropertyName("distance")] public double Distance { get; set; }
        [JsonPropertyName("duration")] public double Duration { get; set; }
        [JsonPropertyName("geometry")] public OsrmGeometry? Geometry { get; set; }
    }

    private class OsrmGeometry
    {
        [JsonPropertyName("coordinates")] public List<double[]>? Coordinates { get; set; }
    }
}
