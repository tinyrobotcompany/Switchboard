using System.Text.Json;

namespace Switchboard.Api.Security;

/// <summary>
/// <c>POST /api/session</c> with <c>{"token":"…"}</c>: exchanges the start-up token for the session cookie
/// (ADR-0004 §3). Any body without the right token, including a malformed or oversized one, gives 401.
/// </summary>
public static class SessionExchange
{
    private const int MaxBodyBytes = 4096;

    public static IEndpointRouteBuilder MapSessionExchange(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/session", ExchangeAsync);
        // Answers only with a valid session cookie (the guard refuses the rest), so the page can tell a browser that
        // dropped the cookie (Safari, with a Secure cookie on http://127.0.0.1) from a working sign-in.
        endpoints.MapGet("/api/session", (HttpResponse response) =>
        {
            response.Headers.CacheControl = "no-store"; // A cached 204 must never stand in for a real check.
            return TypedResults.NoContent();
        });
        return endpoints;
    }

    private static async Task<IResult> ExchangeAsync(HttpContext context, StartupSecrets secrets)
    {
        var token = await ReadTokenAsync(context.Request, context.RequestAborted);
        if (!secrets.IsToken(token))
        {
            return TypedResults.Unauthorized();
        }

        context.Response.Cookies.Append(LocalRequestGuard.SessionCookieName, secrets.SessionSecret, new CookieOptions
        {
            HttpOnly = true,
            Secure = true, // Chrome keeps Secure cookies on http://127.0.0.1, a trustworthy origin.
            SameSite = SameSiteMode.Strict,
            Path = "/api",
        });
        return TypedResults.NoContent();
    }

    private static async Task<string?> ReadTokenAsync(HttpRequest request, CancellationToken cancellation)
    {
        var buffer = new byte[MaxBodyBytes + 1];
        var length = await request.Body.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, cancellation);
        if (length > MaxBodyBytes)
        {
            return null;
        }

        try
        {
            using var body = JsonDocument.Parse(buffer.AsMemory(0, length));
            return body.RootElement.ValueKind == JsonValueKind.Object
                && body.RootElement.TryGetProperty("token", out var token)
                && token.ValueKind == JsonValueKind.String
                ? token.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
