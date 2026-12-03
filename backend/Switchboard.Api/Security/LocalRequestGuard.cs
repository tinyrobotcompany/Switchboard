using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace Switchboard.Api.Security;

/// <summary>
/// The first middleware for every request (ADR-0004 §3 and §4), in this order:
/// <list type="number">
/// <item>Host must be exactly <c>127.0.0.1:&lt;port&gt;</c> or <c>localhost:&lt;port&gt;</c>, otherwise 403 (DNS rebinding).</item>
/// <item>A state-changing request or a WebSocket upgrade must carry exactly the matching Origin, otherwise 403.</item>
/// <item>A request under <c>/api</c> needs the session cookie, otherwise 401, except the token exchange and health.</item>
/// </list>
/// Rejections are logged with their reason only, never with header or cookie values.
/// </summary>
public sealed class LocalRequestGuard
{
    public const string SessionCookieName = "switchboard_session";

    private static readonly PathString Api = "/api";
    private static readonly PathString SessionPath = "/api/session";
    private static readonly PathString HealthPath = "/api/health";

    private readonly RequestDelegate next;
    private readonly StartupSecrets secrets;
    private readonly ILogger<LocalRequestGuard> logger;
    private readonly string[] allowedHosts;
    private readonly string[] allowedOrigins;

    public LocalRequestGuard(
        RequestDelegate next, IOptions<LocalServerOptions> options, StartupSecrets secrets, ILogger<LocalRequestGuard> logger)
    {
        this.next = next;
        this.secrets = secrets;
        this.logger = logger;
        var port = options.Value.Port;
        allowedHosts = [$"127.0.0.1:{port}", $"localhost:{port}"];
        allowedOrigins = [.. allowedHosts.Select(host => $"http://{host}")];
    }

    public Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;
        if (!IsOneOf(request.Headers.Host, allowedHosts))
        {
            return Reject(context, StatusCodes.Status403Forbidden, "the Host is not Switchboard");
        }

        if (NeedsOrigin(request) && !IsOneOf(request.Headers.Origin, allowedOrigins))
        {
            return Reject(context, StatusCodes.Status403Forbidden, "the Origin is missing or not Switchboard");
        }

        if (NeedsSession(request) && !secrets.IsSessionSecret(request.Cookies[SessionCookieName]))
        {
            return Reject(context, StatusCodes.Status401Unauthorized, "the session cookie is missing or not valid");
        }

        return next(context);
    }

    private static bool IsOneOf(StringValues header, string[] allowed) =>
        header.Count == 1 && allowed.Contains(header[0], StringComparer.Ordinal);

    private static bool NeedsOrigin(HttpRequest request) =>
        !(HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) || HttpMethods.IsOptions(request.Method))
        || IsWebSocketUpgrade(request);

    private static bool IsWebSocketUpgrade(HttpRequest request) =>
        request.Headers.Upgrade.Any(value => value?.Contains("websocket", StringComparison.OrdinalIgnoreCase) == true);

    private static bool NeedsSession(HttpRequest request)
    {
        if (!request.Path.StartsWithSegments(Api))
        {
            return false;
        }

        var isTokenExchange = HttpMethods.IsPost(request.Method) && request.Path.Equals(SessionPath);
        var isHealth = HttpMethods.IsGet(request.Method) && request.Path.Equals(HealthPath);
        return !(isTokenExchange || isHealth);
    }

    private Task Reject(HttpContext context, int statusCode, string reason)
    {
        logger.LogWarning("Rejected a request with {StatusCode}: {Reason}.", statusCode, reason);
        context.Response.StatusCode = statusCode;
        return Task.CompletedTask;
    }
}
