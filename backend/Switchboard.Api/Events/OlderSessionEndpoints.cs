using Switchboard.Application.Sessions;

namespace Switchboard.Api.Events;

/// <summary>
/// Sessions older than the start-up window (issue #72; docs/contracts/session-events.md): how many are not loaded,
/// and loading the next page, newest first. Loaded sessions then arrive over <c>/api/events</c> like any other. The
/// guard has already checked Host, Origin and the session cookie (ADR-0004).
/// </summary>
public static class OlderSessionEndpoints
{
    /// <summary>A page: enough to fill the sidebar's Earlier section, few enough to read at once.</summary>
    public const int PageSize = 20;

    public static void MapOlderSessions(this WebApplication app)
    {
        app.MapGet("/api/sessions/older", (IOlderSessions older) => TypedResults.Ok(new { remaining = older.Remaining }));
        // A page still waiting for another stops if the browser goes away; one that has started reading finishes.
        app.MapPost("/api/sessions/older", async (IOlderSessions older, CancellationToken cancellationToken) =>
        {
            var page = await older.LoadAsync(PageSize, cancellationToken);
            return TypedResults.Ok(new { loaded = page.Loaded, remaining = page.Remaining });
        });
    }
}
