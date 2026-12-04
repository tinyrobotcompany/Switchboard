using System.Globalization;
using System.Text.Json;
using Switchboard.Application.Sessions;

namespace Switchboard.Api.Events;

/// <summary>
/// <c>GET /api/events</c> (SWB-041, #35): server-sent events for the browser. The first event,
/// <c>snapshot</c>, lists every session; each <c>session</c> event then carries one changed session in its latest
/// state (docs/contracts/session-model.md). Event ids are <c>&lt;start&gt;:&lt;version&gt;</c>, so a browser that
/// reconnects with <c>Last-Event-ID</c> gets only the sessions changed since, and after a server restart a fresh
/// snapshot.
/// </summary>
public sealed class SessionEventStream(SessionCatalog catalog)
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

        try
        {
            while (true)
            {
                await catalog.WaitForChangeAsync(since.Value, stopping);
                var changes = catalog.ChangesSince(since.Value);
                foreach (var change in changes.Sessions)
                {
                    await WriteAsync(response, "session", change.Version, change.Session, stopping);
                }

                since = changes.Version;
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
}
