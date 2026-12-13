using System.Net.Http.Json;
using LARGA.Dispatch.Api;
using LARGA.Dispatch.Models;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

namespace LARGA.Dispatch.Services;

/// <summary>Either the value or the error message to show, never an exception.</summary>
public record ApiResult<T>(T? Value, string? Error);

/// <summary>
/// The only way the pages reach data: every method is one call to our own REST API (see the Api folder).
/// </summary>
public class DispatchApiClient(
    IHttpClientFactory httpFactory, IConfiguration config, IServer server, ILogger<DispatchApiClient> logger)
{
    public Task<ApiResult<DashboardStats>> GetStatsAsync() => SendAsync<DashboardStats>(HttpMethod.Get, "dashboard/stats");
    public Task<ApiResult<DashboardConditions>> GetConditionsAsync() => SendAsync<DashboardConditions>(HttpMethod.Get, "dashboard/conditions");

    public Task<ApiResult<GeoResult>> FindPlaceAsync(string name) =>
        SendAsync<GeoResult>(HttpMethod.Get, $"places/search?q={Uri.EscapeDataString(name)}");
    public Task<ApiResult<GeoResult>> GetAddressAsync(double lat, double lng) =>
        SendAsync<GeoResult>(HttpMethod.Get, FormattableString.Invariant($"places/reverse?lat={lat}&lng={lng}"));
    public Task<ApiResult<RouteResult>> GetRouteAsync(GeoResult from, GeoResult to) =>
        SendAsync<RouteResult>(HttpMethod.Get, FormattableString.Invariant(
            $"routes?fromLat={from.Lat}&fromLng={from.Lng}&toLat={to.Lat}&toLng={to.Lng}"));
    public Task<ApiResult<FareQuote>> EstimateFareAsync(FareRequest request) =>
        SendAsync<FareQuote>(HttpMethod.Post, "fares/estimate", request);

    public Task<ApiResult<List<Trip>>> GetTripsAsync() => SendAsync<List<Trip>>(HttpMethod.Get, "trips");
    public Task<ApiResult<TripResult>> CreateTripAsync(BookingRequest request) => SendAsync<TripResult>(HttpMethod.Post, "trips", request);
    public Task<ApiResult<TripResult>> AssignDriverAsync(int tripId, int driverId) =>
        SendAsync<TripResult>(HttpMethod.Post, $"trips/{tripId}/assign?driverId={driverId}");
    public Task<ApiResult<Trip>> CompleteTripAsync(int tripId) => SendAsync<Trip>(HttpMethod.Post, $"trips/{tripId}/complete");
    public Task<ApiResult<Trip>> CancelTripAsync(int tripId) => SendAsync<Trip>(HttpMethod.Post, $"trips/{tripId}/cancel");

    public Task<ApiResult<List<DriverInfo>>> GetDriversAsync() => SendAsync<List<DriverInfo>>(HttpMethod.Get, "drivers");
    public Task<ApiResult<DriverInfo>> AddDriverAsync(DriverRequest request) => SendAsync<DriverInfo>(HttpMethod.Post, "drivers", request);
    public Task<ApiResult<object>> DeleteDriverAsync(int driverId) => SendAsync<object>(HttpMethod.Delete, $"drivers/{driverId}");
    public Task<ApiResult<string[]>> SuggestVehiclesAsync(string text) =>
        SendAsync<string[]>(HttpMethod.Get, $"vehicles?q={Uri.EscapeDataString(text)}");

    private async Task<ApiResult<T>> SendAsync<T>(HttpMethod method, string path, object? body = null)
    {
        try
        {
            using HttpRequestMessage request = new(method, $"{BaseUrl()}/api/{path}");
            request.Headers.Add(ApiSupport.KeyHeader, config["Api:Key"] ?? "");
            if (body is not null) request.Content = JsonContent.Create(body);

            using HttpResponseMessage response = await httpFactory.CreateClient().SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                ApiError? error = await response.Content.ReadFromJsonAsync<ApiError>();
                return new(default, error?.Error ?? $"The request failed ({(int)response.StatusCode}).");
            }
            return response.StatusCode == System.Net.HttpStatusCode.NoContent
                ? new(default, null)
                : new(await response.Content.ReadFromJsonAsync<T>(), null);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "{Method} /api/{Path} failed", method, path);
            return new(default, "Could not reach the server. Please try again.");
        }
    }

    // Uses the address this server listens on, not the one in the visitor's request. A visitor can
    // fake the latter, which would send our API key to another site.
    private string BaseUrl()
    {
        if (config["Api:BaseUrl"] is { Length: > 0 } configured) return configured.TrimEnd('/');

        ICollection<string> addresses = server.Features.Get<IServerAddressesFeature>()?.Addresses ?? [];
        string address = addresses.FirstOrDefault(a => a.StartsWith("https:")) ?? addresses.First();
        BindingAddress binding = BindingAddress.Parse(address);
        return $"{binding.Scheme}://localhost:{binding.Port}";
    }
}
