using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using Switchboard.Api.Security;
using Switchboard.Application.Plans;
using Switchboard.Application.Terminals;
using Switchboard.Domain.Plans;
using Switchboard.Infrastructure.Plans;

namespace Switchboard.Api.Plans;

/// <summary>
/// <c>POST /api/plans/{id}/planner</c> (Simon, 2026-12-17; rules CP1–CP15 in docs/rules/CP-connect-planner.md): Simon tells
/// Switchboard which of its running terminals is the planner of a plan started by hand. The choice is checked against
/// Switchboard's own list of terminals, never taken from plan.json, and recorded in Switchboard's own
/// <c>&lt;state&gt;/planners/&lt;id&gt;.json</c>, outside the plan folder the agent writes in.
/// </summary>
public static class PlanConnectEndpoint
{
    private const int MaxBodyBytes = 1024; // CP11
    private static readonly TimeSpan StartWindow = TimeSpan.FromMinutes(1); // CP16
    private const int MaxTerminalLength = 64; // CP9
    private const string Unreadable = "Switchboard could not read the request. Reload the page and try again.";
    private const string NotThere = "This plan is no longer there. Reload the page.";
    private const string CouldNotRecord = "Switchboard could not record the planner. Try again.";
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private const UnixFileMode PrivateFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    public static void MapPlanConnect(this WebApplication app) => app.MapPost("/api/plans/{id}/planner", ConnectAsync);

    private static async Task<IResult> ConnectAsync(
        string id, HttpContext context, ITerminalHost terminals, PlannerNotices notices, IOptions<LocalServerOptions> options, CancellationToken cancellationToken)
    {
        if (OperatingSystem.IsWindows())
        {
            return Error(StatusCodes.Status501NotImplemented, "Plans run on macOS and Linux only.");
        }

        if (!PlanId.IsValid(id) || Path.GetFileName(id) != id)
        {
            return Error(StatusCodes.Status404NotFound, NotThere);
        }

        if (TerminalOf(await ReadBodyAsync(context.Request, cancellationToken)) is not { } terminal)
        {
            return Error(StatusCodes.Status400BadRequest, Unreadable);
        }

        var state = options.Value.StateDirectory;
        var plans = Path.Combine(state, "plans");
        string? pending;
        var gate = PlanLocks.For(id); // Shared with sends, archive, restore and delete (CP14).
        await gate.WaitAsync(cancellationToken);
        try
        {
            await PlanLocks.Connects.WaitAsync(cancellationToken); // Every connect, across plans (CP14).
            try
            {
                var folder = PlanLocks.FolderIn(plans, id);
                if (!Directory.Exists(folder) || new DirectoryInfo(folder).LinkTarget is not null
                    || new PlanFolder(state).Read(id) is not PlanRead.Good)
                {
                    return Error(StatusCodes.Status404NotFound, NotThere);
                }

                var start = new FileInfo(Path.Combine(folder, "start.json"));
                if (start.Exists && start.LastWriteTimeUtc > DateTime.UtcNow - StartWindow)
                {
                    return Error(StatusCodes.Status409Conflict, "This plan is still starting. Try again in a moment."); // CP16
                }

                // Matched exactly against Switchboard's own list (CP9, CP10): nothing from the request reaches tmux or a path.
                HashSet<string> running;
                try
                {
                    running = (await terminals.ListAsync(CancellationToken.None)).Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
                }
                catch (Exception error) when (error is TerminalHostException or InvalidOperationException)
                {
                    return Error(StatusCodes.Status503ServiceUnavailable, "Switchboard could not read its terminals. Try again."); // CP13
                }
                if (!running.Contains(terminal))
                {
                    return Error(StatusCodes.Status409Conflict, "That terminal is no longer running. Choose another.");
                }

                if (PlanLocks.RecordedPlanner(state, id, folder) is { } recorded && running.Contains(recorded))
                {
                    return Error(StatusCodes.Status409Conflict, "This plan's planner is connected and running."); // CP8
                }

                if (OtherPlansOf(state, plans, id).Any(other => PlanLocks.RecordedPlanner(state, other.Id, other.Folder) == terminal))
                {
                    return Error(StatusCodes.Status409Conflict, "That terminal is already the planner of another plan."); // CP14
                }

                if (!Record(state, id, terminal))
                {
                    return Error(StatusCodes.Status500InternalServerError, CouldNotRecord); // CP13
                }

                pending = PlanView.Unread(Path.Combine(folder, "replies")).Count > 0 ? terminal : null;
            }
            finally
            {
                PlanLocks.Connects.Release();
            }
        }
        finally
        {
            gate.Release();
        }

        if (pending is not null)
        {
            await notices.RequestAsync(pending, CancellationToken.None); // CP6: under the usual rules, once it waits.
        }

        return Results.NoContent();
    }

    /// <summary>The terminal of a body that is exactly <c>{ "terminal": "&lt;at most 64 characters&gt;" }</c>, or null (CP9).</summary>
    private static string? TerminalOf(byte[]? body)
    {
        if (body is null)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object && root.EnumerateObject().Count() == 1
                && root.TryGetProperty("terminal", out var terminal) && terminal.ValueKind == JsonValueKind.String
                && terminal.GetString() is { Length: > 0 and <= MaxTerminalLength } value
                ? value
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The other plans, listed or archived (CP14), as real folders (never links).</summary>
    private static IEnumerable<(string Id, string Folder)> OtherPlansOf(string state, string plans, string id)
    {
        var archive = Path.Combine(state, "archive", "plans");
        var archiveIsOwn = new DirectoryInfo(Path.Combine(state, "archive")).LinkTarget is null && new DirectoryInfo(archive).LinkTarget is null;
        foreach (var parent in archiveIsOwn ? new[] { plans, archive } : [plans])
        {
            IEnumerable<string> folders;
            try
            {
                folders = Directory.Exists(parent) ? [.. Directory.EnumerateDirectories(parent)] : [];
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                folders = [];
            }

            foreach (var folder in folders)
            {
                var other = Path.GetFileName(folder);
                if (other != id && PlanId.IsValid(other) && new DirectoryInfo(folder).LinkTarget is null)
                {
                    yield return (other, PlanLocks.FolderIn(parent, other));
                }
            }
        }
    }

    /// <summary>
    /// Writes the connection through a private temporary file and a rename (CP4), so it is never half written; on any
    /// failure, nothing is left behind (CP13). A connections folder that is a link is never written through.
    /// </summary>
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private static bool Record(string state, string id, string terminal)
    {
        var final = PlanLocks.ConnectionFile(state, id);
        var folder = Path.GetDirectoryName(final)!;
        var temporary = Path.Combine(folder, $".{Guid.NewGuid():N}.tmp");
        try
        {
            if (new DirectoryInfo(folder).LinkTarget is not null || File.Exists(folder))
            {
                return false;
            }

            Directory.CreateDirectory(folder, OwnerOnly);
            File.SetUnixFileMode(folder, OwnerOnly); // Also when it already existed (CP4).
            if (new DirectoryInfo(folder).LinkTarget is not null)
            {
                return false; // Made a link meanwhile: never written through (CP11).
            }
            var text = new JsonObject
            {
                ["schemaVersion"] = 1,
                ["terminal"] = terminal,
                ["connectedAt"] = DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture), // CP12
            }.ToJsonString();
            using (var stream = new FileStream(temporary, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = PrivateFile }))
            {
                stream.Write(System.Text.Encoding.UTF8.GetBytes(text));
            }

            File.Move(temporary, final, overwrite: true);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            try
            {
                File.Delete(temporary);
            }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
            {
                // Nothing more can be done; the temporary file is never read.
            }

            return false;
        }
    }

    /// <summary>At most 1 KiB, read no further (CP11); null when larger.</summary>
    private static async Task<byte[]?> ReadBodyAsync(HttpRequest request, CancellationToken cancellationToken)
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

        return length > MaxBodyBytes ? null : buffer[..length];
    }

    private static IResult Error(int status, string message) => TypedResults.Json(new { error = message }, statusCode: status);
}
