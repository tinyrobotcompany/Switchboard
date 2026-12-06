using System.Text.Json;
using Microsoft.Extensions.Options;
using Switchboard.Api.Security;
using Switchboard.Application.Terminals;
using Switchboard.Domain.Sessions;
using Switchboard.Infrastructure.Terminals;

namespace Switchboard.Api.Terminals;

/// <summary>
/// The terminals Switchboard runs agents in (docs/contracts/terminal-socket.md): list, start (PRD CTL-01, SWB-062 #45),
/// stop (CTL-03; the page asks Simon first) and the live socket (CTL-02). The guard has already checked Host, Origin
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
        app.MapGet("/api/terminals", async (ITerminalHost terminals, CancellationToken cancellationToken) =>
            TypedResults.Json(await terminals.ListAsync(cancellationToken), SessionContract.JsonOptions));
        app.MapPost("/api/terminals", StartAsync);
        app.MapDelete("/api/terminals/{id}", StopAsync);
        app.Map("/api/terminals/{id}/socket", (HttpContext context, string id, ITerminalHost terminals) => TerminalSocket.RunAsync(context, id, terminals));
    }

    private static async Task<IResult> StartAsync(
        HttpContext context, ITerminalHost terminals, IOptions<LocalServerOptions> options, CancellationToken cancellationToken)
    {
        var request = await ReadStartAsync(context.Request, cancellationToken);
        if (request is not var (agent, folder))
        {
            return Error(StatusCodes.Status400BadRequest, """Send {"agent":"claudeCode"|"codex","projectDirectory":"/absolute/path"}.""");
        }

        var project = ProjectFolder.InsideHome(options.Value.HomeDirectory, folder);
        if (project is null)
        {
            return Error(StatusCodes.Status400BadRequest, FolderRefused);
        }

        try
        {
            // Not cancelled with the request: once asked, the start finishes or fails by the tmux timeout, so a browser
            // that goes away never leaves a half-made start behind.
            var started = await terminals.StartAsync(new TerminalStart(agent, project, StartColumns, StartRows), CancellationToken.None);
            return TypedResults.Json(started, SessionContract.JsonOptions, statusCode: StatusCodes.Status201Created);
        }
        catch (ArgumentException)
        {
            return Error(StatusCodes.Status400BadRequest, FolderRefused);
        }
        catch (Exception error) when (error is TmuxException or InvalidOperationException)
        {
            return Error(StatusCodes.Status500InternalServerError, $"The agent could not be started: {error.Message}");
        }
    }

    private static async Task<IResult> StopAsync(string id, ITerminalHost terminals)
    {
        try
        {
            // Not cancelled with the request: once asked, the stop finishes (the adapter also bounds each tmux call).
            return await terminals.StopAsync(id, CancellationToken.None) ? TypedResults.NoContent() : TypedResults.NotFound();
        }
        catch (Exception error) when (error is TmuxException or InvalidOperationException)
        {
            return Error(StatusCodes.Status500InternalServerError, $"The agent could not be stopped: {error.Message}");
        }
    }

    /// <summary>The agent and folder from <c>{"agent":"claudeCode"|"codex","projectDirectory":"…"}</c>, otherwise null.</summary>
    private static async Task<(AgentKind Agent, string Folder)?> ReadStartAsync(HttpRequest request, CancellationToken cancellationToken)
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
            return kind is { } known ? (known, folder.GetString()!) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static IResult Error(int status, string message) => TypedResults.Json(new { error = message }, statusCode: status);
}
