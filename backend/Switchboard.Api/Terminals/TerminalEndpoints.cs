using System.Text.Json;
using Microsoft.Extensions.Options;
using Switchboard.Api.Security;
using Switchboard.Application.Sessions;
using Switchboard.Application.Terminals;
using Switchboard.Domain.Sessions;

namespace Switchboard.Api.Terminals;

/// <summary>
/// The terminals Switchboard runs agents in (docs/contracts/terminal-socket.md): list, start (PRD CTL-01, SWB-062 #45)
/// or resume a session Switchboard shows (Simon's review, point 3), stop (CTL-03; the page asks Simon first) and the
/// live socket (CTL-02). The guard has already checked Host, Origin
/// and the session cookie (ADR-0004).
/// </summary>
public static class TerminalEndpoints
{
    /// <summary>The size a terminal starts with; the page resizes it to its window as soon as it opens it.</summary>
    private const int StartColumns = 120;
    private const int StartRows = 40;
    private const int MaxBodyBytes = 16 * 1024;
    private const string FolderRefused = "Choose an existing folder inside your home folder.";

    public static void MapTerminals(this WebApplication app)
    {
        // Each terminal with the session it runs, so a session card can open it.
        app.MapGet("/api/terminals", async (
            ITerminalHost terminals, SessionCatalog sessions, ILoggerFactory loggers, CancellationToken cancellationToken) =>
        {
            var logger = loggers.CreateLogger(typeof(TerminalEndpoints));
            var listed = await TerminalSessions.ListAsync(
                terminals, sessions.Launches(), cancellationToken,
                (terminal, session, error) => logger.LogWarning(
                    "Could not keep session {Session} with terminal {Terminal}; it is matched again next time: {Reason}",
                    session, terminal.Id, error.Message));
            return TypedResults.Json(listed, SessionContract.JsonOptions);
        });
        // Tab completion of the project folder in New agent (Simon, 2026-12-10).
        app.MapGet("/api/folders", (string? path, IOptions<LocalServerOptions> options) =>
            TypedResults.Json(new { folders = ProjectFolder.Completions(options.Value.HomeDirectory, path ?? "") }, SessionContract.JsonOptions));
        app.MapPost("/api/terminals", StartAsync);
        app.MapDelete("/api/terminals/{id}", StopAsync);
        app.MapPost("/api/terminals/{id}/shells/{taskId}/stop", StopShellAsync);
        app.Map("/api/terminals/{id}/socket", (HttpContext context, string id, ITerminalHost terminals, TerminalInputGate input) => TerminalSocket.RunAsync(context, id, terminals, input));
    }

    private static async Task<IResult> StartAsync(
        HttpContext context, ITerminalHost terminals, SessionCatalog sessions, IOptions<LocalServerOptions> options,
        CancellationToken cancellationToken)
    {
        var request = await ReadStartAsync(context.Request, cancellationToken);
        if (request is null)
        {
            return Error(
                StatusCodes.Status400BadRequest,
                """Send {"agent":"claudeCode"|"codex","projectDirectory":"/absolute/path"} or {"resume":"<session id>"}.""");
        }

        // A resume takes its agent and folder from the session as Switchboard read it, never from the page.
        var launch = request.Resume is { } id ? sessions.LaunchOf(id) : new SessionLaunch(request.Agent, request.Folder);
        if (launch is null)
        {
            return Error(StatusCodes.Status404NotFound, "Switchboard does not show that session.");
        }

        var (agent, folder) = (launch.Agent, launch.Directory);
        var project = ProjectFolder.InsideHome(options.Value.HomeDirectory, folder);
        if (project is null)
        {
            return Error(StatusCodes.Status400BadRequest, FolderRefused);
        }

        try
        {
            // Not cancelled with the request: once asked, the start finishes or fails by the tmux timeout, so a browser
            // that goes away never leaves a half-made start behind.
            var started = await terminals.StartAsync(
                new TerminalStart(agent, project, StartColumns, StartRows, request.Resume), CancellationToken.None);
            return TypedResults.Json(started, SessionContract.JsonOptions, statusCode: StatusCodes.Status201Created);
        }
        catch (ArgumentException)
        {
            return Error(StatusCodes.Status400BadRequest, FolderRefused);
        }
        catch (Exception error) when (error is TerminalHostException or InvalidOperationException)
        {
            return Error(StatusCodes.Status500InternalServerError, $"The agent could not be started: {error.Message}");
        }
    }

    private static async Task<IResult> StopShellAsync(string id, string taskId, BackgroundShellControl shells, CancellationToken cancellationToken)
    {
        try
        {
            var reason = await shells.StopAsync(id, taskId, cancellationToken);
            return reason is null ? TypedResults.StatusCode(StatusCodes.Status202Accepted) : Error(StatusCodes.Status409Conflict, reason);
        }
        catch (TerminalHostException)
        {
            return Error(StatusCodes.Status503ServiceUnavailable, "The terminal is unavailable. Check the shell before trying again.");
        }
    }

    private static async Task<IResult> StopAsync(string id, ITerminalHost terminals)
    {
        try
        {
            // Not cancelled with the request: once asked, the stop finishes (the adapter also bounds each tmux call).
            return await terminals.StopAsync(id, CancellationToken.None) ? TypedResults.NoContent() : TypedResults.NotFound();
        }
        catch (Exception error) when (error is TerminalHostException or InvalidOperationException)
        {
            return Error(StatusCodes.Status500InternalServerError, $"The agent could not be stopped: {error.Message}");
        }
    }

    /// <summary>A start: an agent and folder, or (with <see cref="Resume"/> set) the id of a session to continue.</summary>
    private sealed record StartRequest(AgentKind Agent, string Folder, string? Resume);

    /// <summary>
    /// <c>{"agent":"claudeCode"|"codex","projectDirectory":"…"}</c> or <c>{"resume":"&lt;session id&gt;"}</c> alone,
    /// otherwise null.
    /// </summary>
    private static async Task<StartRequest?> ReadStartAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        if (request.ContentLength > MaxBodyBytes)
        {
            return null;
        }

        var buffer = new byte[MaxBodyBytes + 1];
        var length = 0;
        int read;
        while (length < buffer.Length && (read = await request.Body.ReadAsync(buffer.AsMemory(length), cancellationToken)) > 0)
        {
            length += read;
        }

        if (length > MaxBodyBytes)
        {
            return null;
        }

        try
        {
            using var body = JsonDocument.Parse(buffer.AsMemory(0, length));
            var root = body.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("resume", out var resume))
            {
                // A session id only (a UUID), checked here so a malformed one is refused before any lookup.
                return resume.ValueKind == JsonValueKind.String && root.EnumerateObject().Count() == 1
                    && Guid.TryParseExact(resume.GetString(), "D", out _)
                    ? new StartRequest(default, "", resume.GetString())
                    : null;
            }

            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("agent", out var agent) || agent.ValueKind != JsonValueKind.String
                || !root.TryGetProperty("projectDirectory", out var folder) || folder.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            AgentKind? kind = agent.GetString() switch
            {
                "claudeCode" => AgentKind.ClaudeCode,
                "codex" => AgentKind.Codex,
                _ => null,
            };
            return kind is { } known ? new StartRequest(known, folder.GetString()!, null) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static IResult Error(int status, string message) => TypedResults.Json(new { error = message }, statusCode: status);
}
