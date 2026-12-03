using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace Switchboard.Api.Security;

/// <summary>
/// The first middleware for every request (ADR-0004 §3 and §4), in this order:
/// <list type="number">
/// <item>Host must be <c>127.0.0.1:&lt;port&gt;</c> or <c>localhost:&lt;port&gt;</c> (letter case ignored), otherwise 403 (DNS rebinding).</item>
/// <item>A state-changing request or a WebSocket upgrade must carry exactly one matching Origin (letter case ignored), otherwise 403.</item>
/// <item>A request under <c>/api</c> needs the session cookie, otherwise 401, except the token exchange and health. A path that
/// reaches <c>/api</c> through an encoded slash, a backslash or doubled slashes counts as under <c>/api</c> too (fail closed).</item>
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
        header.Count == 1 && allowed.Contains(header[0], StringComparer.OrdinalIgnoreCase);

    private static bool NeedsOrigin(HttpRequest request) =>
        !(HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) || HttpMethods.IsOptions(request.Method))
        || IsWebSocketUpgrade(request);

    private static bool IsWebSocketUpgrade(HttpRequest request) =>
        request.Headers.Upgrade.Any(value => value?.Contains("websocket", StringComparison.OrdinalIgnoreCase) == true);

    private static bool NeedsSession(HttpRequest request)
    {
        if (!new PathString(Normalised(request.Path)).StartsWithSegments(Api))
        {
            return false;
        }

        // The exemptions match the path exactly as received, case included (PathString.Equals ignores case),
        // so an encoded or upper-case variant still needs the cookie.
        var isTokenExchange = HttpMethods.IsPost(request.Method) && IsExactly(request.Path, SessionPath);
        var isHealth = HttpMethods.IsGet(request.Method) && IsExactly(request.Path, HealthPath);
        return !(isTokenExchange || isHealth);
    }

    /// <summary>
    /// The path with every encoded slash and backslash turned into a slash and repeated slashes collapsed, so
    /// <c>/api%2Fsessions</c>, <c>/api\sessions</c> and <c>//api/sessions</c> all count as under <c>/api</c>.
    /// </summary>
    private static bool IsExactly(PathString path, PathString expected) =>
        string.Equals(path.Value, expected.Value, StringComparison.Ordinal);

    private static string Normalised(PathString path)
    {
        var value = (path.Value ?? "")
            .Replace("%2F", "/", StringComparison.OrdinalIgnoreCase)
            .Replace("%5C", "/", StringComparison.OrdinalIgnoreCase)
            .Replace('\\', '/');
        while (value.Contains("//", StringComparison.Ordinal))
        {
            value = value.Replace("//", "/", StringComparison.Ordinal);
        }

        return value;
    }

    private Task Reject(HttpContext context, int statusCode, string reason)
    {
        logger.LogWarning("Rejected a request with {StatusCode}: {Reason}.", statusCode, reason);
        context.Response.StatusCode = statusCode;
        return Task.CompletedTask;
    }
}
