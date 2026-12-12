using System.Collections.Concurrent;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using LocalRag.Application;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace LocalRag.Api;

/// <summary>
/// Runs before everything else. A web page on another site can make the browser send requests to this address,
/// so the host name, the origin, and the browser's own "where did this come from" header are all checked.
/// </summary>
internal sealed class RequestGuard(RequestDelegate next, IOptions<RagOptions> options)
{
    private readonly string[] _hosts = [$"127.0.0.1:{options.Value.WebPort}", $"localhost:{options.Value.WebPort}"];

    public async Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;
        // An unknown host name means a DNS rebinding attempt: another site's name pointed at this Mac.
        if (!_hosts.Contains(request.Host.Value, StringComparer.OrdinalIgnoreCase)) { context.Response.StatusCode = StatusCodes.Status421MisdirectedRequest; return; }
        var origin = request.Headers.Origin.ToString();
        var site = request.Headers["Sec-Fetch-Site"].ToString();
        var opensPage = HttpMethods.IsGet(request.Method) && request.Headers["Sec-Fetch-Mode"] == "navigate";
        if (origin.Length > 0 && !string.Equals(origin, $"http://{request.Host.Value}", StringComparison.OrdinalIgnoreCase)
            || site is "cross-site" or "same-site" && !opensPage) // "same-site" is another port on this Mac
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        var headers = context.Response.Headers;
        headers.ContentSecurityPolicy = $"default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self'; connect-src 'self' ws://{request.Host.Value}; form-action 'self'; base-uri 'self'; frame-ancestors 'none'";
        headers.XContentTypeOptions = "nosniff";
        headers["Referrer-Policy"] = "no-referrer";
        headers["Cross-Origin-Opener-Policy"] = "same-origin";
        headers["Cross-Origin-Resource-Policy"] = "same-origin";
        headers.CacheControl = "no-store"; // answers and documents must not stay in the browser's cache
        await next(context);
    }
}

/// <summary>For programs: "Authorization: Bearer" with the key from secrets/api.key.</summary>
internal sealed class KeyAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> scheme, ILoggerFactory log, UrlEncoder encoder, IOptions<RagOptions> options)
    : AuthenticationHandler<AuthenticationSchemeOptions>(scheme, log, encoder)
{
    public const string Name = "Key";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.Ordinal)) return AuthenticateResult.NoResult();
        var expected = (await File.ReadAllTextAsync(options.Value.ApiKeyPath, Context.RequestAborted)).Trim();
        if (expected.Length < 32 || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(header[7..]), Encoding.UTF8.GetBytes(expected))) return AuthenticateResult.Fail("Wrong key");
        return AuthenticateResult.Success(new(SignIn.Owner(Name), Name));
    }
}

/// <summary>One-time codes that sign a browser in. They are useless afterwards, so it does not matter that they stay in its history.</summary>
internal sealed class SignInCodes(TimeProvider time)
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(1);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _codes = new();

    public string Create()
    {
        foreach (var old in _codes.Where(c => c.Value < time.GetUtcNow())) _codes.TryRemove(old);
        var code = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        _codes[code] = time.GetUtcNow() + Lifetime;
        return code;
    }

    public bool Use(string? code) => code is not null && _codes.TryRemove(code, out var expires) && expires >= time.GetUtcNow();
}

internal static class SignIn
{
    public static ClaimsPrincipal Owner(string scheme) => new(new ClaimsIdentity([new Claim(ClaimTypes.Name, "owner")], scheme));

    public static void AddLocalSecurity(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System).AddSingleton<SignInCodes>();
        services.AddAuthentication("Any")
            .AddPolicyScheme("Any", null, o => o.ForwardDefaultSelector = c => c.Request.Headers.Authorization.Count > 0 ? KeyAuthentication.Name : CookieAuthenticationDefaults.AuthenticationScheme)
            .AddScheme<AuthenticationSchemeOptions, KeyAuthentication>(KeyAuthentication.Name, null)
            .AddCookie(o =>
            {
                o.Cookie.Name = "localrag";
                o.Cookie.HttpOnly = true;
                o.Cookie.SameSite = SameSiteMode.Strict;
                o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest; // plain HTTP, but it never leaves this Mac
                o.ExpireTimeSpan = TimeSpan.FromDays(7);
                o.Events.OnRedirectToLogin = c =>
                {
                    if (c.Request.Path.StartsWithSegments("/api") || !HttpMethods.IsGet(c.Request.Method)) c.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    else c.Response.Redirect("/signed-out");
                    return Task.CompletedTask;
                };
            });
        // Everything needs a signed-in user unless it says otherwise.
        services.AddAuthorizationBuilder().SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
        services.AddCascadingAuthenticationState();
    }

    public static void MapSignIn(this WebApplication app)
    {
        app.MapGet("/healthz", () => Results.Ok()).AllowAnonymous().ExcludeFromDescription();
        app.MapPost("/api/v1/sign-in-codes", (SignInCodes codes) => Results.Ok(new { Code = codes.Create() }))
            .RequireAuthorization(new AuthorizationPolicyBuilder(KeyAuthentication.Name).RequireAuthenticatedUser().Build()).ExcludeFromDescription();
        app.MapGet("/sign-in", async (string? code, SignInCodes codes, HttpContext context) =>
        {
            if (!codes.Use(code)) return Results.Redirect("/signed-out");
            await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, Owner("Cookie"), new AuthenticationProperties { IsPersistent = true });
            return Results.Redirect("/");
        }).AllowAnonymous().ExcludeFromDescription();
        app.MapGet("/signed-out", () => Results.Content("""
            <!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width"><title>LocalRag</title><link rel="stylesheet" href="/_content/LocalRag.Web/app.css"></head>
            <body><main class="signed-out"><h1>Open LocalRag from the Terminal</h1><p>For your privacy, this page needs a fresh sign-in. In the project folder, run:</p><pre>./rag open</pre></main></body></html>
            """, "text/html; charset=utf-8")).AllowAnonymous().ExcludeFromDescription();
    }
}
