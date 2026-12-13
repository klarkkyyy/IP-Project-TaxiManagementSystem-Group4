using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;

namespace LARGA.Dispatch.Api;

/// <summary>What every endpoint shares: the API key check, JSON errors, and input checks.</summary>
public static class ApiSupport
{
    public const string KeyHeader = "X-Api-Key";

    public static IResult Error(int status, string message) => Results.Json(new ApiError(message), statusCode: status);

    /// <summary>
    /// Callers must send the key from the "Api:Key" setting. With no key set, the API is open on a
    /// developer's computer but refuses every call on a deployed server, so it is never public by accident.
    /// </summary>
    public static async ValueTask<object?> RequireApiKey(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        HttpContext http = context.HttpContext;
        string? expected = http.RequestServices.GetRequiredService<IConfiguration>()["Api:Key"];

        if (string.IsNullOrWhiteSpace(expected))
        {
            return http.RequestServices.GetRequiredService<IHostEnvironment>().IsDevelopment()
                ? await next(context)
                : Error(StatusCodes.Status503ServiceUnavailable, "The API key is not set up on this server (Api:Key).");
        }

        // Compared in constant time so response times do not reveal the key.
        byte[] sent = Encoding.UTF8.GetBytes(http.Request.Headers[KeyHeader].ToString());
        return CryptographicOperations.FixedTimeEquals(sent, Encoding.UTF8.GetBytes(expected))
            ? await next(context)
            : Error(StatusCodes.Status401Unauthorized, $"Missing or wrong API key. Send it in the {KeyHeader} header.");
    }

    /// <summary>Turns unexpected failures under /api into JSON instead of an HTML error page.</summary>
    public static async Task JsonErrors(HttpContext context, RequestDelegate next)
    {
        try
        {
            await next(context);
        }
        catch (Exception ex) when (!context.Response.HasStarted && !context.RequestAborted.IsCancellationRequested)
        {
            (int status, string message) = ex switch
            {
                BadHttpRequestException bad => (bad.StatusCode, "The request is not valid. Check the parameters and the JSON body."),
                // Nominatim or OSRM failed or took too long.
                HttpRequestException or TaskCanceledException => (StatusCodes.Status502BadGateway, "An outside map service did not respond. Please try again."),
                _ => (StatusCodes.Status500InternalServerError, "Something went wrong on the server.")
            };
            if (status >= 500)
            {
                context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("LARGA.Api")
                    .LogError(ex, "{Method} {Path} failed", context.Request.Method, context.Request.Path);
            }
            await Error(status, message).ExecuteAsync(context);
        }
    }

    public static bool IsValid(PointRequest? p) => p is not null && IsValidPoint(p.Lat, p.Lng);

    public static bool IsValidPoint(double lat, double lng) => lat is >= -90 and <= 90 && lng is >= -180 and <= 180;

    public static bool IsValidEmail(string email) => MailAddress.TryCreate(email, out _);
}
