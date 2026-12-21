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
        string id, HttpContext context, ITerminalHost terminals, PlannerNotices notices, PlanCatalog catalog, IOptions<LocalServerOptions> options, CancellationToken cancellationToken)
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
            var folder = PlanLocks.FolderIn(plans, id);
            if (!Directory.Exists(folder) || new DirectoryInfo(folder).LinkTarget is not null
                || new PlanFolder(state).Read(id) is not PlanRead.Good)
            {
                return Error(StatusCodes.Status404NotFound, NotThere);
            }

            // Matched exactly against Switchboard's own list (CP9, CP10): nothing from the request reaches tmux or a path.
            // Listed under this plan's lock only, never the one every connect shares, so a slow tmux delays no other plan (CF2).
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

            // This plan's own record only changes under this plan's lock, which is held.
            if (PlanLocks.RecordedPlanner(state, id) is { } recorded)
            {
                if (running.Contains(recorded))
                {
                    return Error(StatusCodes.Status409Conflict, "This plan's planner is connected and running."); // CP8
                }

                // Switchboard's own time, never the plan folder's; a time in the future is not "starting" (CP16, CP17).
                if (PlanLocks.StartRecordedAt(state, id) is { } at && at <= DateTimeOffset.UtcNow && at > DateTimeOffset.UtcNow - StartWindow)
                {
                    return Error(StatusCodes.Status409Conflict, "This plan is still starting. Try again in a moment.");
                }
            }

            await PlanLocks.Connects.WaitAsync(cancellationToken); // The uniqueness check and the write, across plans (CP14).
            try
            {
                var taken = OtherRecordsName(state, id, terminal);
                if (taken is null)
                {
                    return Error(StatusCodes.Status503ServiceUnavailable, "Switchboard could not read its planner records. Try again."); // CP13
                }

                if (taken.Value)
                {
                    return Error(StatusCodes.Status409Conflict, "That terminal is already the planner of another plan."); // CP14
                }

                if (!PlanLocks.WriteRecord(state, id, terminal, atStart: false))
                {
                    return Error(StatusCodes.Status500InternalServerError, CouldNotRecord); // CP13
                }
            }
            finally
            {
                PlanLocks.Connects.Release();
            }

            catalog.Touch(id); // CF1: every open page learns of the new planner, although plan.json did not change.
            pending = PlanView.Unread(Path.Combine(folder, "replies")).Count > 0 ? terminal : null;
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

    /// <summary>
    /// Whether another plan's record, listed or archived, already names this terminal (CP14); null when a records folder
    /// cannot be listed, or whether it exists cannot be told, so the check never passes on an error (CP13).
    /// </summary>
    private static bool? OtherRecordsName(string state, string id, string terminal)
    {
        foreach (var archived in new[] { false, true })
        {
            var folder = PlanLocks.RecordsFolder(state, archived);
            if (!PlanLocks.RecordsAreOwn(state, archived))
            {
                continue; // A link is never read (PF4).
            }

            IEnumerable<string> files;
            try
            {
                files = [.. Directory.EnumerateFiles(folder, "*.json")];
            }
            catch (DirectoryNotFoundException)
            {
                continue; // Only a folder that is not there is an empty one.
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return null;
            }

            foreach (var file in files)
            {
                var other = Path.GetFileNameWithoutExtension(file);
                if ((archived || other != id) && PlanId.IsValid(other) && PlanLocks.RecordedPlanner(state, other, archived) == terminal)
                {
                    return true;
                }
            }
        }

        return false;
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
