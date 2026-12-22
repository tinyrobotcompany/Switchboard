using System.Globalization;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging;

namespace Switchboard.Api.Tests.Security;

/// <summary>
/// Hosts Switchboard in memory with a temporary state directory, a non-default port and captured logs,
/// so no test touches ~/.switchboard. Each instance is one "start" of Switchboard.
/// </summary>
public sealed class SwitchboardFactory : WebApplicationFactory<Program>
{
    public const int Port = 4821;
    public const string CookieName = "switchboard_session";
    public static readonly string LocalOrigin = $"http://127.0.0.1:{Port}";

    private readonly bool ownsStateDirectory;

    public SwitchboardFactory(string? stateDirectory = null)
    {
        ownsStateDirectory = stateDirectory is null;
        StateDirectory = stateDirectory ?? TemporaryDirectory.Create();
        Directory.CreateDirectory(HomeDirectory);
    }

    public string StateDirectory { get; }

    /// <summary>Claude Code project logs for this start: an empty temporary folder, never the real one.</summary>
    public string ClaudeProjectsRoot => Path.Combine(StateDirectory, "logs", "claude", "projects");

    /// <summary>Codex session logs for this start: an empty temporary folder, never the real one.</summary>
    public string CodexSessionsRoot => Path.Combine(StateDirectory, "logs", "codex", "sessions");

    /// <summary>The folder of UI files to serve, or null for none (the default when nothing is configured).</summary>
    public string? UiRoot { get; init; }

    /// <summary>The home folder agents may be started in: a temporary folder, never the real one.</summary>
    public string HomeDirectory => Path.Combine(StateDirectory, "home");

    /// <summary>The tmux socket for this start's terminals: a throwaway name, never Switchboard's real server.</summary>
    public string TmuxSocket { get; } = $"switchboard-test-{Guid.NewGuid():N}";

    public CapturingLoggerProvider Logs { get; } = new();

    /// <summary>More settings for this start, applied before it starts (for example a fake gh for the factory board).</summary>
    public Dictionary<string, string> Settings { get; } = [];

    public string TokenPath => Path.Combine(StateDirectory, "token");

    /// <summary>Starts the app (if not yet started) and returns the token it wrote for this start.</summary>
    public string ReadToken()
    {
        _ = Server;
        return File.ReadAllText(TokenPath);
    }

    /// <summary>A client whose requests carry <c>Host: 127.0.0.1:4821</c>, without automatic cookies.</summary>
    public HttpClient CreateLocalClient(string authority = "127.0.0.1") =>
        CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri($"http://{authority}:{Port}"),
            HandleCookies = false,
            AllowAutoRedirect = false,
        });

    /// <summary>Exchanges <paramref name="token"/> from the right Origin and returns the response.</summary>
    public static Task<HttpResponseMessage> PostSessionAsync(HttpClient client, string? token, string? origin = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/session")
        {
            Content = new StringContent(
                token is null ? "{}" : $"{{\"token\":\"{token}\"}}", Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Origin", origin ?? LocalOrigin);
        return client.SendAsync(request);
    }

    /// <summary>Signs in with this start's token and returns the session secret from the cookie.</summary>
    public async Task<string> SignInAsync(HttpClient client)
    {
        using var response = await PostSessionAsync(client, ReadToken());
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var setCookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        var pair = setCookie.Split(';')[0];
        Assert.StartsWith(CookieName + "=", pair, StringComparison.Ordinal);
        return pair[(CookieName.Length + 1)..];
    }

    public static HttpRequestMessage WithCookie(HttpRequestMessage request, string sessionSecret)
    {
        request.Headers.Add("Cookie", $"{CookieName}={sessionSecret}");
        return request;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Switchboard:StateDirectory", StateDirectory);
        builder.UseSetting("Switchboard:Port", Port.ToString(CultureInfo.InvariantCulture));
        builder.UseSetting("Switchboard:Logs:ClaudeProjectsRoot", ClaudeProjectsRoot);
        builder.UseSetting("Switchboard:Logs:CodexSessionsRoot", CodexSessionsRoot);
        builder.UseSetting("Switchboard:Tmux:Socket", TmuxSocket);
        builder.UseSetting("Switchboard:HomeDirectory", HomeDirectory);
        if (UiRoot is not null)
        {
            builder.UseSetting("Switchboard:UiRoot", UiRoot);
        }

        foreach (var (key, value) in Settings)
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureLogging(logging => logging.AddProvider(Logs).SetMinimumLevel(LogLevel.Trace));
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing && ownsStateDirectory && Directory.Exists(StateDirectory))
        {
            Directory.Delete(StateDirectory, recursive: true);
        }
    }
}

internal static class TemporaryDirectory
{
    /// <summary>A new directory under the test run's temp path (scripts/test.sh points it at .artifacts/).</summary>
    public static string Create()
    {
        var path = Path.Combine(Path.GetTempPath(), "switchboard-api-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }
}
