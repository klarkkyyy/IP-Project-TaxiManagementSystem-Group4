using System.Net;
using System.Net.Http.Json;
using System.Text;
using LARGA.Dispatch.Api;
using LARGA.Dispatch.Models;
using LARGA.Dispatch.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LARGA.Dispatch.Tests;

/// <summary>Calls the real API over HTTP, with its own database, no email, and faked outside services.</summary>
public sealed class ApiTests : IDisposable
{
    private readonly TestApp _app = new();
    private readonly HttpClient _http;

    private static readonly PointRequest Pickup = new(10.30, 123.90, "SM City Cebu");
    private static readonly PointRequest Dropoff = new(10.33, 123.95);

    public ApiTests() => _http = _app.CreateClient();

    public void Dispose() => _app.Dispose();

    [Fact]
    public async Task BookingGoesFromEstimateToCompleted()
    {
        // 10 km and 25 min: 45 + 135 + 50 = 230
        FareQuote quote = await Read<FareQuote>(await _http.PostAsJsonAsync("/api/fares/estimate", new FareRequest(Pickup, Dropoff)));
        Assert.Equal(230m, quote.Fare);

        HttpResponseMessage created = await Book(quotedFare: quote.Fare);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Trip trip = (await Read<TripResult>(created)).Trip;
        Assert.Equal($"/api/trips/{trip.Id}", created.Headers.Location?.ToString());
        Assert.Equal(230m, trip.Fare);
        Assert.Equal("SM City Cebu", trip.PickupAddress);
        Assert.Equal("Fake address", trip.DropoffAddress); // looked up because it was not sent

        Trip assigned = (await Read<TripResult>(await Post($"/api/trips/{trip.Id}/assign?driverId=1"))).Trip;
        Assert.Equal(TripStatus.Assigned, assigned.Status);
        Assert.Equal("Juan Dela Cruz", assigned.Driver?.Name);

        List<DriverInfo> free = (await _http.GetFromJsonAsync<List<DriverInfo>>("/api/drivers?available=true"))!;
        Assert.DoesNotContain(free, d => d.Id == 1);

        Assert.Equal(TripStatus.Completed, (await Read<Trip>(await Post($"/api/trips/{trip.Id}/complete"))).Status);

        DashboardStats stats = (await _http.GetFromJsonAsync<DashboardStats>("/api/dashboard/stats"))!;
        Assert.Equal(230m, stats.RevenueToday);
        Assert.Empty(stats.OpenBookings);
    }

    [Fact]
    public async Task StatusRulesAreEnforced()
    {
        Trip trip = (await Read<TripResult>(await Book())).Trip;

        await AssertError(HttpStatusCode.Conflict, await Post($"/api/trips/{trip.Id}/complete")); // no driver yet
        Assert.Equal(TripStatus.Cancelled, (await Read<Trip>(await Post($"/api/trips/{trip.Id}/cancel"))).Status);
        await AssertError(HttpStatusCode.Conflict, await Post($"/api/trips/{trip.Id}/cancel"));
        await AssertError(HttpStatusCode.Conflict, await Post($"/api/trips/{trip.Id}/assign?driverId=1"));
        await AssertError(HttpStatusCode.NotFound, await Post("/api/trips/999/complete"));
        await AssertError(HttpStatusCode.NotFound, await _http.GetAsync("/api/trips/999"));
    }

    [Fact]
    public async Task BookingIsRefusedWhenTheFareChangedSinceTheQuote()
    {
        _app.Outside.Raining = true; // 230 becomes 253
        string message = await AssertError(HttpStatusCode.Conflict, await Book(quotedFare: 230m));
        Assert.Contains("253", message);
        Assert.Empty((await _http.GetFromJsonAsync<List<Trip>>("/api/trips"))!);
    }

    [Fact]
    public async Task InvalidRequestsGetJsonErrors()
    {
        await AssertError(HttpStatusCode.BadRequest, await _http.PostAsJsonAsync("/api/trips", new BookingRequest(" ", "", Pickup, Dropoff)));
        await AssertError(HttpStatusCode.BadRequest, await _http.PostAsJsonAsync("/api/trips", new BookingRequest("Ana", "not an email", Pickup, Dropoff)));
        await AssertError(HttpStatusCode.BadRequest, await _http.PostAsJsonAsync("/api/trips", new BookingRequest("Ana", "", Pickup, null)));
        await AssertError(HttpStatusCode.BadRequest, await _http.PostAsJsonAsync("/api/trips", new BookingRequest("Ana", "", Pickup, new(95, 0))));
        await AssertError(HttpStatusCode.BadRequest, await _http.PostAsync("/api/trips", new StringContent("{oops", Encoding.UTF8, "application/json")));
        await AssertError(HttpStatusCode.BadRequest, await _http.GetAsync("/api/trips?status=Nope"));
        await AssertError(HttpStatusCode.BadRequest, await _http.GetAsync("/api/places/reverse?lat=NaN&lng=1"));
        await AssertError(HttpStatusCode.BadRequest, await _http.PostAsJsonAsync("/api/drivers", new DriverRequest("", "", "", "")));
    }

    [Fact]
    public async Task OutsideFailuresAreReportedClearly()
    {
        _app.Outside.RouteStatus = HttpStatusCode.BadRequest; // how OSRM says "NoRoute"
        await AssertError(HttpStatusCode.NotFound, await Book());
        _app.Outside.RouteStatus = HttpStatusCode.ServiceUnavailable;
        await AssertError(HttpStatusCode.BadGateway, await Book());
    }

    [Fact]
    public async Task DriversCanBeAddedListedAndDeleted()
    {
        HttpResponseMessage created = await _http.PostAsJsonAsync("/api/drivers", new DriverRequest(" Ana ", "0917", "ABC 123", "Toyota Vios"));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        DriverInfo driver = await Read<DriverInfo>(created);
        Assert.Equal("Ana", driver.Name);

        Assert.Equal(HttpStatusCode.NoContent, (await _http.DeleteAsync($"/api/drivers/{driver.Id}")).StatusCode);
        await AssertError(HttpStatusCode.NotFound, await _http.GetAsync($"/api/drivers/{driver.Id}"));
    }

    [Fact]
    public async Task ConditionsShowTheSameSurchargeAsTheFare()
    {
        _app.Outside.Raining = true;
        DashboardConditions conditions = (await _http.GetFromJsonAsync<DashboardConditions>("/api/dashboard/conditions"))!;
        Assert.Equal(10, conditions.SurchargePercent);
        Assert.Equal(["rain"], conditions.SurchargeReasons);
        Assert.Equal(21, FareCalculator.SurchargePercent(isHoliday: true, isRaining: true));
    }

    [Theory]
    [InlineData("clearsky_night", "Clear", 0)]
    [InlineData("lightrainshowers_day", "Rain showers", 10)]
    [InlineData("heavyrainandthunder", "Thunderstorm", 10)]
    public async Task BackupWeatherIsUsedWhenOpenMeteoFails(string symbol, string condition, int surcharge)
    {
        _app.Outside.OpenMeteoStatus = HttpStatusCode.TooManyRequests;
        _app.Outside.BackupSymbol = symbol;

        DashboardConditions conditions = (await _http.GetFromJsonAsync<DashboardConditions>("/api/dashboard/conditions"))!;

        Assert.Equal(new WeatherSnapshot(27.8, condition, 18, "MET Norway"), conditions.Weather);
        Assert.Equal(surcharge, conditions.SurchargePercent);
    }

    [Fact]
    public async Task BookingStillWorksWithoutAnyWeather()
    {
        _app.Outside.OpenMeteoStatus = HttpStatusCode.TooManyRequests;
        _app.Outside.BackupSymbol = null;
        Assert.Equal(230m, (await Read<TripResult>(await Book())).Trip.Fare);
    }

    [Fact]
    public async Task ApiKeyIsRequiredOnceSet()
    {
        using TestApp app = new(("Api:Key", "secret"));
        using HttpClient http = app.CreateClient();
        await AssertError(HttpStatusCode.Unauthorized, await http.GetAsync("/api/trips"));

        http.DefaultRequestHeaders.Add("X-Api-Key", "wrong");
        await AssertError(HttpStatusCode.Unauthorized, await http.DeleteAsync("/api/drivers/1"));

        http.DefaultRequestHeaders.Remove("X-Api-Key");
        http.DefaultRequestHeaders.Add("X-Api-Key", "secret");
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/api/trips")).StatusCode);
    }

    [Fact]
    public async Task DeployedServerWithoutAKeyRefusesCalls()
    {
        using TestApp app = new() { Environment = "Production" };
        using HttpClient http = app.CreateClient();
        await AssertError(HttpStatusCode.ServiceUnavailable, await http.GetAsync("/api/trips"));
    }

    [Fact]
    public async Task PagesNeedTheLoginOnADeployedServer()
    {
        using TestApp app = new(("Site:Password", "open sesame")) { Environment = "Production" };
        using HttpClient http = app.CreateClient(new() { AllowAutoRedirect = false });

        foreach (string page in new[] { "/", "/trips", "/drivers", "/new-booking" })
        {
            HttpResponseMessage response = await http.GetAsync(page);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.StartsWith("/login", response.Headers.Location!.PathAndQuery);
        }
        // Blazor's live connection runs the page code, so it has to be locked as well.
        Assert.Equal(HttpStatusCode.Redirect, (await http.PostAsync("/_blazor/negotiate?negotiateVersion=1", null)).StatusCode);

        Assert.Contains("Wrong password", await (await LogIn(http, "guess")).Content.ReadAsStringAsync());
        Assert.Equal("/", (await LogIn(http, "open sesame")).Headers.Location?.ToString());
        Assert.Equal(HttpStatusCode.OK, (await http.PostAsync("/_blazor/negotiate?negotiateVersion=1", null)).StatusCode);
    }

    [Fact]
    public async Task DeployedServerWithoutAPasswordStaysLocked()
    {
        using TestApp app = new() { Environment = "Production" };
        using HttpClient http = app.CreateClient(new() { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Redirect, (await http.GetAsync("/trips")).StatusCode);
        Assert.Contains("not set up", await (await LogIn(http, "")).Content.ReadAsStringAsync());
    }

    private static async Task<HttpResponseMessage> LogIn(HttpClient http, string password)
    {
        string page = await http.GetStringAsync("/login");
        string token = System.Text.RegularExpressions.Regex.Match(page, "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"").Groups[1].Value;
        return await http.PostAsync("/login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["password"] = password,
            ["__RequestVerificationToken"] = token
        }));
    }

    [Fact]
    public async Task SwaggerListsTheEndpoints()
    {
        string json = await _http.GetStringAsync("/swagger/v1/swagger.json");
        Assert.Contains("/api/trips/{id}/assign", json);
        Assert.Contains("/api/dashboard/stats", json);
    }

    private Task<HttpResponseMessage> Book(decimal? quotedFare = null) =>
        _http.PostAsJsonAsync("/api/trips", new BookingRequest("Ana", "", Pickup, Dropoff, quotedFare));

    private Task<HttpResponseMessage> Post(string url) => _http.PostAsync(url, null);

    private static async Task<T> Read<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task<string> AssertError(HttpStatusCode expected, HttpResponseMessage response)
    {
        Assert.Equal(expected, response.StatusCode);
        string message = (await response.Content.ReadFromJsonAsync<ApiError>())!.Error;
        Assert.NotEmpty(message);
        return message;
    }
}

internal sealed class TestApp(params (string Key, string Value)[] settings) : WebApplicationFactory<Program>
{
    private readonly string _database = Path.Combine(Path.GetTempPath(), $"larga-test-{Guid.NewGuid():N}.db");

    public string Environment { get; init; } = "Development";
    public OutsideServices Outside { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(Environment);
        // Overrides the developer's appsettings.Local.json, so tests never send real email.
        builder.ConfigureAppConfiguration(config => config.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:Dispatch"] = $"Data Source={_database}",
                ["Email:Username"] = "",
                ["Email:Password"] = "",
                ["Api:Key"] = "",
                ["Site:Password"] = ""
            }.Concat(settings.Select(s => new KeyValuePair<string, string?>(s.Key, s.Value)))
             .GroupBy(s => s.Key).Select(g => g.Last())));
        builder.ConfigureTestServices(services => services.ConfigureHttpClientDefaults(
            http => http.ConfigurePrimaryHttpMessageHandler(() => new OutsideHandler(Outside))));
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        SqliteConnection.ClearAllPools();
        foreach (string suffix in new[] { "", "-shm", "-wal" }) File.Delete(_database + suffix);
    }
}

internal sealed class OutsideServices
{
    public bool Raining { get; set; }
    public HttpStatusCode OpenMeteoStatus { get; set; } = HttpStatusCode.OK;
    public string? BackupSymbol { get; set; } // null: the backup weather service is down too
    public HttpStatusCode RouteStatus { get; set; } = HttpStatusCode.OK;
}

/// <summary>Stands in for Nominatim, OSRM, Open-Meteo, MET Norway and Nager.Date.</summary>
internal sealed class OutsideHandler(OutsideServices outside) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        (HttpStatusCode status, string json) = request.RequestUri!.Host switch
        {
            "nominatim.openstreetmap.org" => (HttpStatusCode.OK, """{"display_name":"Fake address"}"""),
            "router.project-osrm.org" => (outside.RouteStatus,
                """{"routes":[{"distance":10000,"duration":1500,"geometry":{"coordinates":[[123.9,10.3],[123.95,10.33]]}}]}"""),
            "api.met.no" => (outside.BackupSymbol is null ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK,
                $$"""
                {"properties":{"timeseries":[{"time":"{{DateTime.UtcNow.AddMinutes(-5):O}}","data":{
                  "instant":{"details":{"air_temperature":27.8,"wind_speed":5} },
                  "next_1_hours":{"summary":{"symbol_code":"{{outside.BackupSymbol}}"} } } },
                {"time":"{{DateTime.UtcNow.AddHours(1):O}}","data":{"instant":{"details":{"air_temperature":99,"wind_speed":99} } } }]} }
                """),
            "api.open-meteo.com" => (outside.OpenMeteoStatus,
                $$"""{"current":{"temperature_2m":29,"weather_code":{{(outside.Raining ? 61 : 0)}},"wind_speed_10m":10} }"""),
            "date.nager.at" => (HttpStatusCode.OK, "[]"),
            _ => throw new InvalidOperationException($"Unexpected call to {request.RequestUri}")
        };
        return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
    }
}
