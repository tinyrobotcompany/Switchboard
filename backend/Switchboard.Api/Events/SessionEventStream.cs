using System.Globalization;
using System.Text.Json;
using Switchboard.Api.Plans;
using Switchboard.Application.Plans;
using Switchboard.Application.Sessions;

namespace Switchboard.Api.Events;

/// <summary>
/// <c>GET /api/events</c> (SWB-041, #35): server-sent events for the browser. The first event,
/// <c>snapshot</c>, lists every session; each <c>session</c> event then carries one changed session in its latest
/// state (docs/contracts/session-model.md). Event ids are <c>&lt;start&gt;:&lt;version&gt;</c>, so a browser that
/// reconnects with <c>Last-Event-ID</c> gets only the sessions changed since, and after a server restart a fresh
/// snapshot.
/// Plans (#168) follow: each listed plan once per connection as a <c>plan</c> event, then a <c>plan</c> event for each
/// changed plan, and <c>planRemoved</c> (<c>{ id }</c>) for each plan whose folder is gone. Plan events carry no id, so
/// <c>Last-Event-ID</c> keeps naming the last session change.
/// </summary>
public sealed class SessionEventStream(SessionCatalog catalog, PlanCatalog plans, Microsoft.Extensions.Options.IOptions<Switchboard.Api.Security.LocalServerOptions> options)
{
    // Versions restart with the server, so an id is only resumable within the same start.
    private readonly string start = Guid.NewGuid().ToString("N");

    public async Task RunAsync(HttpContext context)
    {
        var response = context.Response;
        response.ContentType = "text/event-stream";
        response.Headers.CacheControl = "no-cache";
        var stopping = context.RequestAborted;

        var since = ResumableVersion(context.Request.Headers["Last-Event-ID"]);
        if (since is null)
        {
            var all = catalog.ChangesSince(0);
            await WriteAsync(response, "snapshot", all.Version, all.Sessions.Select(change => change.Session).ToList(), stopping);
            since = all.Version;
        }
        else
        {
            await response.Body.FlushAsync(stopping); // Headers now, even when nothing has changed yet.
        }

        long plansSince = 0;
        try
        {
            while (true)
            {
                var changes = catalog.ChangesSince(since.Value);
                foreach (var change in changes.Sessions)
                {
                    await WriteAsync(response, "session", change.Version, change.Session, stopping);
                }

                since = changes.Version;
                plansSince = await WritePlansAsync(response, plansSince, stopping);
                await EitherChangeAsync(since.Value, plansSince, stopping);
            }
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            // The browser went away.
        }
    }

    /// <summary>The version to resume after, or null when the id is missing, unreadable or from another start.</summary>
    private long? ResumableVersion(string? lastEventId)
    {
        var parts = lastEventId?.Split(':');
        return parts is [var idStart, var text]
            && idStart == start
            && long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var version)
            && version <= catalog.Version
                ? version
                : null;
    }

    private async Task WriteAsync(HttpResponse response, string type, long version, object data, CancellationToken stopping)
    {
        // JSON is written on one line (strings escape their line breaks), as one data field needs.
        var json = JsonSerializer.Serialize(data, SessionContract.JsonOptions);
        await response.WriteAsync($"event: {type}\nid: {start}:{version}\ndata: {json}\n\n", stopping);
        await response.Body.FlushAsync(stopping);
    }

    /// <summary>
    /// Writes the plans changed after <paramref name="since"/>. A connection's first pass (0) sends every plan and every
    /// plan known to be gone, so a page that reconnects drops the plans removed while it was away.
    /// </summary>
    private async Task<long> WritePlansAsync(HttpResponse response, long since, CancellationToken stopping)
    {
        var changes = plans.ChangesSince(since);
        foreach (var change in changes.Plans)
        {
            if (change.Entry is { } entry)
            {
                await WriteWithoutIdAsync(response, "plan", PlanView.Of(entry, options.Value.StateDirectory), stopping); // CP5: with its recorded planner.
            }
            else
            {
                await WriteWithoutIdAsync(response, "planRemoved", new { id = change.Id }, stopping);
            }
        }

        return changes.Version;
    }

    /// <summary>Completes when the sessions or the plans change, and leaves no waiter behind on the other.</summary>
    private async Task EitherChangeAsync(long sessionsSince, long plansSince, CancellationToken stopping)
    {
        using var either = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        var first = await Task.WhenAny(catalog.WaitForChangeAsync(sessionsSince, either.Token), plans.WaitForChangeAsync(plansSince, either.Token));
        await either.CancelAsync();
        await first; // Throws when the browser went away.
    }

    /// <summary>An event without an id, so the browser keeps the last session id to resume from.</summary>
    private static async Task WriteWithoutIdAsync(HttpResponse response, string type, object data, CancellationToken stopping)
    {
        var json = JsonSerializer.Serialize(data, SessionContract.JsonOptions);
        await response.WriteAsync($"event: {type}\ndata: {json}\n\n", stopping);
        await response.Body.FlushAsync(stopping);
    }
}
