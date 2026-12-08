using Switchboard.Application.Sessions;

namespace Switchboard.Api.Events;

/// <summary>
/// A session's recent conversation for its details (issue #39; docs/contracts/session-model.md): read for one session
/// when its details are open, so the event stream does not carry every session's messages. The guard has already
/// checked Host and the session cookie (ADR-0004).
/// </summary>
public static class SessionMessagesEndpoints
{
    public static void MapSessionMessages(this WebApplication app) =>
        app.MapGet("/api/sessions/{id}/messages", (string id, SessionCatalog sessions) =>
            sessions.MessagesOf(id) is { } messages
                ? Results.Json(messages, SessionContract.JsonOptions)
                : Results.NotFound());
}
