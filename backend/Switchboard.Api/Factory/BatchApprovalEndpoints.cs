using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using Switchboard.Api.Plans;
using Switchboard.Api.Security;
using Switchboard.Application.Plans;
using Switchboard.Application.Sessions;
using Switchboard.Application.Terminals;
using Switchboard.Domain.Factory;
using Switchboard.Domain.Plans;
using Switchboard.Domain.Sessions;
using Switchboard.Infrastructure.Factory;
using Switchboard.Infrastructure.Git;
using Switchboard.Infrastructure.Plans;

namespace Switchboard.Api.Factory;

/// <summary>
/// The titles of each repository's issues, from the last board read Switchboard made of it (BA20), so the batch read
/// names issues without reading GitHub itself.
/// </summary>
public sealed class BoardTitles
{
    private readonly ConcurrentDictionary<string, IReadOnlyDictionary<int, string>> titles = new(StringComparer.OrdinalIgnoreCase);

    public void Remember(BoardView board) =>
        titles[board.Repository] = board.Items.GroupBy(item => item.Number).ToDictionary(group => group.Key, group => group.First().Title);

    public string? Of(string repository, int issue) =>
        titles.TryGetValue(repository, out var known) && known.TryGetValue(issue, out var title) ? title : null;
}

/// <summary>
/// A6 in the Plan tab (docs/rules/BA-batch-approval.md, ADR-0018, #244): <c>POST /api/plans/{id}/batch</c> approves the
/// issues Simon chose, in his order, and <c>GET /api/plans/{id}/batches</c> shows how the plan's batches go. Factory
/// code, not plan code, because the approval reads the board (BA15, BA17; ADR-0010, ADR-0016).
/// </summary>
public static class BatchApprovalEndpoints
{
    private const int MaxBodyBytes = 256 * 1024;
    private const string Unreadable = "Switchboard could not read the request. Reload the page and try again.";
    private const string NotThere = "This plan is no longer there. Reload the page.";
    internal const string Saving = "Switchboard did not finish saving this approval.";
    private const string CouldNotSave = "Switchboard could not save the approval. Try again.";
    private static readonly string[] States = ["started", "starting", "waiting", "skipped", "failed", "removed"]; // BA21: the card's order.

    public static void MapBatchApproval(this WebApplication app)
    {
        app.MapPost("/api/plans/{id}/batch", ApproveAsync);
        app.MapGet("/api/plans/{id}/batches", ReadBatches);
    }

    private static async Task<IResult> ApproveAsync(
        string id, HttpContext context, PlannerNotices notices, IOptions<LocalServerOptions> local, GhCli gh, IOptions<GhOptions> ghOptions,
        PlanCatalog plans, SessionCatalog sessions, GitHubRepositoryOf repositories, RunStartLock starting, BoardTitles titles, TimeProvider clock,
        ITerminalHost terminals, CancellationToken cancellationToken)
    {
        if (OperatingSystem.IsWindows())
        {
            return PlanReplyEndpoint.Error(StatusCodes.Status501NotImplemented, "Plans run on macOS and Linux only.");
        }

        if (!PlanId.IsValid(id))
        {
            return PlanReplyEndpoint.Error(StatusCodes.Status404NotFound, NotThere);
        }

        if (Parse(await ReadBodyAsync(context.Request, cancellationToken)) is not var (revision, issues))
        {
            return PlanReplyEndpoint.Error(StatusCodes.Status400BadRequest, Unreadable);
        }

        var state = local.Value.StateDirectory;
        var gate = PlanLocks.For(id); // BA17: the plan's lock first, then the start lock, never the other way round.
        await gate.WaitAsync(cancellationToken);
        string? planner;
        try
        {
            if (new PlanFolder(state).Read(id) is not PlanRead.Good good)
            {
                return PlanReplyEndpoint.Error(StatusCodes.Status404NotFound, NotThere);
            }

            if (PlanReplies.Problems(new PlanReply(id, revision, "approveBatch", "A6", null, null, issues), good.Plan).FirstOrDefault() is { } problem)
            {
                return PlanReplyEndpoint.Error(StatusCodes.Status409Conflict, problem);
            }

            if (!PlanReplies.ApprovesBatch(good.Plan, good.Workflow))
            {
                return PlanReplyEndpoint.Error(StatusCodes.Status409Conflict, "This approval cannot be given here yet."); // BA2
            }

            var repository = good.Plan.GetProperty("repository").GetProperty("name") is { ValueKind: JsonValueKind.String } named ? named.GetString() : null;
            if (!RepositoryName.IsValid(repository))
            {
                return PlanReplyEndpoint.Error(StatusCodes.Status409Conflict, "This plan has no repository, so A6 cannot be given here."); // BA3
            }

            var planFolder = PlanLocks.FolderIn(Path.Combine(state, "plans"), id);
            if (!Directory.Exists(planFolder) || new DirectoryInfo(planFolder).LinkTarget is not null)
            {
                return PlanReplyEndpoint.Error(StatusCodes.Status404NotFound, NotThere);
            }

            var send = new PlanReplyEndpoint.Send(PlanReplies.ReplyRevision(good.Plan), [new PlanReplyEndpoint.Reply("approveBatch", "A6", null, null, issues)]);
            if (PlanReplyEndpoint.AlreadyDecided(planFolder, send) is { } decided)
            {
                return decided;
            }

            var name = $"{id}-A6-r{send.Revision.ToString(CultureInfo.InvariantCulture)}";
            await starting.Gate.WaitAsync(cancellationToken); // BA17, BA18: the starter never sees a record without its reply.
            try
            {
                // BA18: no reply was found above, so a record of this name is what a failed approval left. It is taken
                // away while nothing started from it; once something did, A6 stays answered.
                if (File.Exists(Path.Combine(state, "factory", "batches", name + ".json")))
                {
                    var left = BatchStarter.Records(state).FirstOrDefault(batch => batch.Name == name)?.Record;
                    if (left is null || left["issues"]!.AsArray().Any(entry => (string?)entry!["state"] != "waiting"))
                    {
                        return PlanReplyEndpoint.Error(StatusCodes.Status409Conflict, "A6 is already answered.");
                    }

                    if (!BatchStarter.Remove(state, name))
                    {
                        return PlanReplyEndpoint.Error(StatusCodes.Status500InternalServerError, CouldNotSave); // BA18: never "already answered".
                    }

                    plans.Touch(id); // BS20
                }

                var refused = await CheckAsync(repository!, issues, state, gh, ghOptions.Value, plans, sessions, repositories, titles, terminals, cancellationToken);
                if (refused is not null)
                {
                    return PlanReplyEndpoint.Error(StatusCodes.Status409Conflict, refused);
                }

                // BA18: the record is written paused, and unpaused only once its reply is saved, so whatever fails in
                // between (the reply, taking the record away, the process itself) leaves a batch that starts nothing.
                var record = Record(name, id, repository!, issues, clock.GetUtcNow());
                var saving = record.DeepClone().AsObject();
                saving["paused"] = new JsonObject { ["at"] = record["approvedAt"]!.DeepClone(), ["reason"] = Saving };
                switch (BatchStarter.Create(state, saving))
                {
                    case BatchStarter.Created.Taken:
                        return PlanReplyEndpoint.Error(StatusCodes.Status409Conflict, "A6 is already answered.");
                    case BatchStarter.Created.Failed:
                        return PlanReplyEndpoint.Error(StatusCodes.Status500InternalServerError, CouldNotSave);
                }

                plans.Touch(id); // BS20: the card shows the batch at once.

                if (PlanReplyEndpoint.Write(Path.Combine(planFolder, "replies"), id, send) is { } failed)
                {
                    BatchStarter.Remove(state, name); // BA18: nothing is left of an approval whose reply could not be written.
                    plans.Touch(id); // BS20
                    return failed;
                }

                // BA18, BS19: when this fails, the reply is saved, so A6 is answered all the same and the planner is told; the
                // record stays paused from saving until the starter takes the pause off on its next round.
                BatchStarter.Replace(state, record);
            }
            finally
            {
                starting.Gate.Release();
            }

            planner = PlanLocks.RecordedPlanner(state, id);
        }
        finally
        {
            gate.Release();
        }

        return await PlanReplyEndpoint.NotifyAsync(planner, 1, notices); // APB12
    }

    /// <summary>BA17: the board read again for this approval alone, and every issue checked; the first problem, or null.</summary>
    private static async Task<string?> CheckAsync(
        string repository, IReadOnlyList<long> issues, string state, GhCli gh, GhOptions options, PlanCatalog plans, SessionCatalog sessions,
        GitHubRepositoryOf repositories, BoardTitles titles, ITerminalHost terminals, CancellationToken cancellationToken)
    {
        var (board, problem) = await FactoryEndpoints.BoardViewAsync(repository, gh, options, cancellationToken);
        if (board is null)
        {
            return problem;
        }

        titles.Remember(board);
        if (board.Truncated)
        {
            return "The board shows only the first 200 issues, so A6 cannot be given here."; // BA6
        }

        if (FactoryEndpoints.RunFolder(repository, plans, sessions, repositories) is null)
        {
            return $"Switchboard knows no folder of {repository}, so no Agent in Chief can start there."; // BA6, FR4
        }

        foreach (var issue in issues)
        {
            var item = board.Items.FirstOrDefault(item => item.Number == issue);
            if (item is null)
            {
                return $"#{issue} is not an open issue of {repository}. Read the board again.";
            }

            if (item.Status != IssueStatus.Ready)
            {
                return $"#{issue} is no longer Ready. Read the board again.";
            }
        }

        List<FactoryEndpoints.RunRecords.Run> going;
        try
        {
            var listed = await FactoryEndpoints.ListedAsync(terminals, cancellationToken);
            going = FactoryEndpoints.RunRecords.Going(FactoryEndpoints.RunsFolder(state), listed, removeEnded: true); // Inside the start lock (FR9).
        }
        catch (Exception error) when (error is TerminalHostException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return "Switchboard could not check the running Agents in Chief, so A6 cannot be given now."; // BA17
        }

        if (issues.FirstOrDefault(issue => going.Any(run => run.Issue == issue && string.Equals(run.Repository, repository, StringComparison.OrdinalIgnoreCase))) is var running and > 0)
        {
            return $"#{running} already has an Agent in Chief. Look in Sessions."; // BA17, FR9
        }

        var records = BatchStarter.Records(state);
        if (records.Any(batch => batch.Record is null))
        {
            return "A batch of this repository cannot be read, so A6 cannot be given now."; // BS3, BS11: it may hold these issues.
        }

        var held = records
            .Where(batch => string.Equals((string)batch.Record!["repository"]!, repository, StringComparison.OrdinalIgnoreCase))
            .SelectMany(batch => BatchStarter.Held(state, batch))
            .ToHashSet();
        return issues.FirstOrDefault(issue => held.Contains((int)issue)) is var taken and > 0 ? $"#{taken} is already waiting in a batch." : null;
    }

    private static JsonObject Record(string name, string plan, string repository, IReadOnlyList<long> issues, DateTimeOffset now)
    {
        var at = now.ToString("O", CultureInfo.InvariantCulture);
        return new JsonObject
        {
            ["schemaVersion"] = 1,
            ["name"] = name,
            ["plan"] = plan,
            ["repository"] = repository,
            ["approvedAt"] = at,
            ["paused"] = null,
            ["issues"] = new JsonArray([.. issues.Select(issue => (JsonNode)new JsonObject
            {
                ["issue"] = (int)issue,
                ["state"] = "waiting",
                ["at"] = at,
                ["reason"] = null,
                ["terminal"] = null,
            })]),
        };
    }

    /// <summary>BA15: exactly <c>{ "revision", "issues" }</c>, every issue a whole JSON number; null otherwise.</summary>
    private static (long Revision, IReadOnlyList<long> Issues)? Parse(byte[]? body)
    {
        if (body is null)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).SequenceEqual(["issues", "revision"]) is false
                || !root.GetProperty("revision").TryGetInt64(out var revision) || revision < 0
                || root.GetProperty("issues") is not { ValueKind: JsonValueKind.Array } items)
            {
                return null;
            }

            var issues = new List<long>();
            foreach (var item in items.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Number || !item.GetRawText().All(c => char.IsAsciiDigit(c) || c == '-') || !item.TryGetInt64(out var issue))
                {
                    return null;
                }

                issues.Add(issue);
            }

            return (revision, issues);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return null;
        }
    }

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

    /// <summary>BA20: the plan's batches, newest first; a refused record by its name only. It reads no GitHub and writes nothing.</summary>
    private static IResult ReadBatches(string id, IOptions<LocalServerOptions> local, PlanCatalog plans, BoardTitles titles)
    {
        if (OperatingSystem.IsWindows())
        {
            return PlanReplyEndpoint.Error(StatusCodes.Status501NotImplemented, "Plans run on macOS and Linux only.");
        }

        if (!PlanId.IsValid(id) || !plans.All().Any(entry => entry.Id == id))
        {
            return PlanReplyEndpoint.Error(StatusCodes.Status404NotFound, NotThere);
        }

        var records = BatchStarter.Records(local.Value.StateDirectory);
        if (records.Any(batch => batch.Name == BatchStarter.UnreadableFolder))
        {
            return PlanReplyEndpoint.Error(StatusCodes.Status503ServiceUnavailable, "Could not read the batches.");
        }

        var mine = records.Where(batch => Of(batch.Name) == id).ToList();
        var batches = mine.Where(batch => batch.Record is null).Select(batch => (object)new { name = batch.Name, unreadable = true })
            .Concat(mine.Where(batch => batch.Record is not null)
                .OrderByDescending(batch => DateTimeOffset.Parse((string)batch.Record!["approvedAt"]!, CultureInfo.InvariantCulture))
                .Select(batch => View(batch.Record!, titles)));
        return Results.Json(new { batches }, SessionContract.JsonOptions);
    }

    private static object View(JsonObject record, BoardTitles titles)
    {
        var repository = (string)record["repository"]!;
        return new
        {
            name = (string)record["name"]!,
            approvedAt = (string)record["approvedAt"]!,
            paused = record["paused"] is JsonObject paused ? new { at = (string)paused["at"]!, reason = SecretMask.Hide((string)paused["reason"]!) } : null,
            issues = record["issues"]!.AsArray().Select(node => node!.AsObject()).Select(entry => new
            {
                issue = (int)entry["issue"]!,
                title = SecretMask.Hide(titles.Of(repository, (int)entry["issue"]!)),
                state = (string)entry["state"]!,
                reason = SecretMask.Hide((string?)entry["reason"]),
            }),
        };
    }

    /// <summary>
    /// BA21: the plan's newest readable batch, summed up for its card; null when it has none. A record of the plan that
    /// cannot be read comes first, since it stops every start (BS3): <c>{ name, unreadable: true }</c>.
    /// </summary>
    public static object? Summary(string stateDirectory, string planId)
    {
        var records = BatchStarter.Records(stateDirectory);
        if (records.FirstOrDefault(batch => batch.Record is null && Of(batch.Name) == planId) is { } unreadable)
        {
            return new { name = unreadable.Name, unreadable = true };
        }

        var newest = records
            .Where(batch => batch.Record is not null && Of(batch.Name) == planId)
            .MaxBy(batch => DateTimeOffset.Parse((string)batch.Record!["approvedAt"]!, CultureInfo.InvariantCulture))?.Record;
        if (newest is null)
        {
            return null;
        }

        var entries = newest["issues"]!.AsArray().Select(node => (string)node!["state"]!).ToList();
        var counts = new JsonObject();
        foreach (var state in States.Where(entries.Contains))
        {
            counts[state] = entries.Count(entry => entry == state);
        }

        return new
        {
            name = (string)newest["name"]!,
            issues = entries.Count,
            counts,
            paused = newest["paused"] is JsonObject paused ? SecretMask.Hide((string)paused["reason"]!) : null,
        };
    }

    /// <summary>The plan id a record name belongs to: everything before <c>-A6-r&lt;digits&gt;</c> (BS1).</summary>
    private static string? Of(string name) => name.LastIndexOf("-A6-r", StringComparison.Ordinal) is var at and >= 0 ? name[..at] : null;
}
