using Switchboard.Application.Sessions;
using Switchboard.Domain.Sessions;

namespace Switchboard.Application.Terminals;

/// <summary>Reads the screen of a terminal Switchboard runs (ADR-0008).</summary>
public interface ITerminalScreens
{
    /// <summary>The text the terminal shows now, or null when it cannot be read, for example because it just ended.</summary>
    Task<string?> ScreenAsync(string id, CancellationToken cancellationToken);
}

/// <summary>
/// Checks the screen of every agent Switchboard runs for an approval dialog and tells its session when one appears or
/// goes (ADR-0008; Simon, 2026-12-10: a Codex app approval was missed while a command approval was caught). Only a
/// change is reported. Nothing is ever answered, and no screen text but the question leaves this class.
/// </summary>
public sealed class ScreenApprovals(ITerminalHost host, ITerminalScreens screens, ISessionEventSink sink)
{
    private readonly Dictionary<string, ScreenRead> shown = new(StringComparer.Ordinal); // What each session's screen showed.
    private static readonly ScreenRead Nothing = new(null, null);

    public async Task CheckAsync(CancellationToken cancellationToken)
    {
        var running = new HashSet<string>(StringComparer.Ordinal);
        foreach (var terminal in await host.ListAsync(cancellationToken))
        {
            if (terminal.SessionId is not { } session)
            {
                continue; // Its session is not known yet, so there is nobody to tell.
            }

            running.Add(session);
            if (await screens.ScreenAsync(terminal.Id, cancellationToken) is not { } screen)
            {
                continue; // Not readable now, for example ending: the next check decides.
            }

            var dialog = AgentScreen.Dialog(screen);
            Report(session, new ScreenRead(dialog?.Question, AgentScreen.Activity(screen), dialog?.Kind ?? AttentionKind.PermissionPrompt));
        }

        foreach (var ended in shown.Keys.Where(session => !running.Contains(session)).ToList())
        {
            Report(ended, Nothing); // It ended while asking or working: nothing waits or runs any more.
        }
    }

    private void Report(string session, ScreenRead read)
    {
        if (shown.GetValueOrDefault(session, Nothing) == read)
        {
            return;
        }

        if (read == Nothing)
        {
            shown.Remove(session);
        }
        else
        {
            shown[session] = read;
        }

        sink.Receive(new SessionEvent(session, null, null, "screen", read));
    }
}
