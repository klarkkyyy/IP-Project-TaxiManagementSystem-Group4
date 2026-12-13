using LARGA.Dispatch.Api;
using LARGA.Dispatch.Components;
using LARGA.Dispatch.Data;
using LARGA.Dispatch.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi.Models;

var builder = WebApplication.CreateBuilder(args);

// Untracked local settings (SMTP email credentials) - see appsettings.Local.json.example.
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// Local SQLite database (a single file, created automatically on first run).
builder.Services.AddDbContextFactory<AppDb>((services, o) => o.UseSqlite(
    services.GetRequiredService<IConfiguration>().GetConnectionString("Dispatch") ?? "Data Source=dispatch.db"));
builder.Services.AddScoped<DriverAvailabilityService>();
builder.Services.AddScoped<BookingService>();
builder.Services.AddScoped<DispatchApiClient>(); // how the pages call our own API
builder.Services.AddHttpClient();

// External API integrations - each one is a small typed HttpClient service.
// Nominatim and the OSRM demo server reject requests without a User-Agent (403 Forbidden),
// so every client sends one.
const string UserAgent = "LARGA-Dispatch/1.0 (student project)";

builder.Services.AddHttpClient<GeocodingService>(c =>
{
    c.BaseAddress = new Uri("https://nominatim.openstreetmap.org/");
    c.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
});

builder.Services.AddHttpClient<RoutingService>(c =>
{
    c.BaseAddress = new Uri("https://router.project-osrm.org/");
    c.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
});

builder.Services.AddMemoryCache();
builder.Services.AddHttpClient<WeatherService>(c =>
{
    c.Timeout = TimeSpan.FromSeconds(10); // then the backup weather service is tried
    c.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
});

builder.Services.AddHttpClient<HolidayService>(c =>
{
    c.BaseAddress = new Uri("https://date.nager.at/");
    c.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
});

builder.Services.AddSingleton<EmailService>();

// Report bad requests the same way on every environment (ApiSupport.JsonErrors turns them into JSON).
builder.Services.Configure<RouteHandlerOptions>(o => o.ThrowOnBadRequest = true);

// Swagger: the page at /swagger that lists every endpoint and lets you try it.
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(o =>
{
    o.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "LARGA Dispatch API",
        Version = "v1",
        Description = "Taxi dispatch: dashboard, bookings, trips and drivers. Errors are returned as { \"error\": \"message\" }."
    });
    o.AddSecurityDefinition("ApiKey", new OpenApiSecurityScheme
    {
        Name = ApiSupport.KeyHeader,
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.ApiKey,
        Description = "The API key. Not needed on localhost unless Api:Key is set."
    });
    o.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        [new OpenApiSecurityScheme { Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "ApiKey" } }] = []
    });
});

builder.Services.AddSiteLogin();

var app = builder.Build();

AppDb.Initialize(app.Services.GetRequiredService<IDbContextFactory<AppDb>>());

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseWhen(c => c.Request.Path.StartsWithSegments("/api"), branch => branch.Use(ApiSupport.JsonErrors));

// Before the login check: the API documentation is public, but calling the API needs the key.
app.UseSwagger();
app.UseSwaggerUI(o => o.DocumentTitle = "LARGA Dispatch API");

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.UseAntiforgery();

app.MapStaticAssets().AllowAnonymous();
app.MapSiteLogin();

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

// Our own REST API: every module of the system. Try it at /swagger.
RouteGroupBuilder api = app.MapGroup("/api").AllowAnonymous().AddEndpointFilter(ApiSupport.RequireApiKey);
api.MapDashboard();
api.MapBooking();
api.MapTrips();
api.MapDrivers();

app.Run();

public partial class Program { }
