using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace LARGA.Dispatch.Api;

/// <summary>
/// One shared dispatcher password for the web pages, from the "Site:Password" setting. With no password
/// set, the pages are open on a developer's computer but locked on a deployed server.
/// The API does not use this login; it has its own key (see ApiSupport).
/// </summary>
public static class SiteLogin
{
    public static void AddSiteLogin(this IServiceCollection services)
    {
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(o => { o.LoginPath = "/login"; o.Cookie.Name = "larga-login"; });

        // Applies to everything that is not marked AllowAnonymous, including Blazor's live connection.
        services.AddAuthorization(o => o.FallbackPolicy = new AuthorizationPolicyBuilder()
            .AddRequirements(new LoginRequirement()).Build());
        services.AddSingleton<IAuthorizationHandler, LoginHandler>();

        // At most 20 attempts a minute, so the password cannot be guessed by trying many.
        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.AddFixedWindowLimiter("login", w => { w.PermitLimit = 20; w.Window = TimeSpan.FromMinutes(1); });
        });
    }

    public static void MapSiteLogin(this WebApplication app)
    {
        app.MapGet("/login", (HttpContext context, IAntiforgery antiforgery) => Page(context, antiforgery, null))
            .AllowAnonymous().ExcludeFromDescription();

        app.MapPost("/login", async ([FromForm] string? password, HttpContext context, IConfiguration config, IAntiforgery antiforgery) =>
        {
            string expected = config["Site:Password"] ?? "";
            if (string.IsNullOrWhiteSpace(expected))
            {
                return Page(context, antiforgery, "The site password is not set up on this server (Site:Password).");
            }
            if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(password ?? ""), Encoding.UTF8.GetBytes(expected)))
            {
                return Page(context, antiforgery, "Wrong password.");
            }

            ClaimsIdentity dispatcher = new([new Claim(ClaimTypes.Name, "Dispatcher")], CookieAuthenticationDefaults.AuthenticationScheme);
            await context.SignInAsync(new ClaimsPrincipal(dispatcher));
            return Results.LocalRedirect("/");
        })
        .AllowAnonymous().ExcludeFromDescription().RequireRateLimiting("login");
    }

    private static IResult Page(HttpContext context, IAntiforgery antiforgery, string? error)
    {
        AntiforgeryTokenSet token = antiforgery.GetAndStoreTokens(context);
        return Results.Content($"""
            <!DOCTYPE html>
            <html lang="en">
            <head>
                <meta charset="utf-8" />
                <meta name="viewport" content="width=device-width, initial-scale=1.0" />
                <title>Log in - LARGA Dispatch</title>
                <link rel="stylesheet" href="/lib/bootstrap/dist/css/bootstrap.min.css" />
                <link rel="stylesheet" href="/app.css" />
            </head>
            <body class="d-flex align-items-center justify-content-center min-vh-100">
                <form method="post" action="/login" class="card"><div class="card-body p-4">
                    <h1 class="page-title">LARGA Dispatch</h1>
                    <label class="form-label" for="password">Dispatcher password</label>
                    <input class="form-control mb-3" type="password" id="password" name="password" autocomplete="current-password" required autofocus />
                    {(error is null ? "" : $"<div class=\"alert alert-danger\">{error}</div>")}
                    <input type="hidden" name="{token.FormFieldName}" value="{token.RequestToken}" />
                    <button class="btn btn-primary w-100">Log in</button>
                </div></form>
            </body>
            </html>
            """, "text/html");
    }

    private class LoginRequirement : IAuthorizationRequirement;

    private class LoginHandler(IConfiguration config, IHostEnvironment environment) : AuthorizationHandler<LoginRequirement>
    {
        protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, LoginRequirement requirement)
        {
            bool openOnLocalhost = environment.IsDevelopment() && string.IsNullOrWhiteSpace(config["Site:Password"]);
            if (openOnLocalhost || context.User.Identity?.IsAuthenticated == true) context.Succeed(requirement);
            return Task.CompletedTask;
        }
    }
}
