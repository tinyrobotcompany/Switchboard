using Switchboard.Application.Sessions;
using Switchboard.Domain.Sessions;

namespace Switchboard.Application.Terminals;

/// <summary>
/// Which session each terminal runs, so a session card can open its terminal (Simon's test of 2026-12-07, point 3).
/// A Claude Code or resumed terminal already knows its session. Codex chooses the id of a new session itself, so a new
/// Codex terminal runs the first Codex session launched in its folder from when it started, and before the next new
/// Codex terminal in that folder started, that no other terminal runs. When none fits, it stays unknown for now rather
/// than take a session that may be another terminal's.
/// </summary>
public static class TerminalSessions
{
    /// <summary>tmux records when a terminal started to the second, so a session a moment earlier still counts.</summary>
    private static readonly TimeSpan StartTolerance = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Every terminal with the session it runs. A new match is recorded with the terminal, so it stays the same even
    /// once the session is no longer read, or after a restart. A match that could not be kept is still listed, and
    /// reported to <paramref name="notKept"/> so it can be logged.
    /// </summary>
    public static async Task<IReadOnlyList<OwnedTerminal>> ListAsync(
        ITerminalHost host, IReadOnlyList<KnownLaunch> launches, CancellationToken cancellationToken,
        Action<OwnedTerminal, string, TerminalHostException>? notKept = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        var listed = await host.ListAsync(cancellationToken);
        var linked = Link(listed, launches);
        foreach (var (before, after) in listed.Zip(linked))
        {
            // Only a session id (a UUID) is kept. Keeping it never fails the list: a match not kept is found again next time.
            if (before.SessionId is null && after.SessionId is { } session && Guid.TryParseExact(session, "D", out _))
            {
                try
                {
                    await host.RecordSessionAsync(after.Id, session, cancellationToken);
                }
                catch (TerminalHostException error)
                {
                    notKept?.Invoke(after, session, error);
                }
            }
        }

        return linked;
    }

    public static IReadOnlyList<OwnedTerminal> Link(IReadOnlyList<OwnedTerminal> terminals, IReadOnlyList<KnownLaunch> launches)
    {
        ArgumentNullException.ThrowIfNull(terminals);
        ArgumentNullException.ThrowIfNull(launches);
        var taken = terminals.Select(t => t.SessionId).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        var unmatched = terminals.Where(t => t.SessionId is null && t.Agent == AgentKind.Codex).OrderBy(t => t.StartedAt).ToList();
        foreach (var terminal in unmatched)
        {
            // tmux records starts to the second: two in one folder that close together cannot be told apart.
            if (unmatched.Any(t => t != terminal && t.ProjectDirectory == terminal.ProjectDirectory
                && (t.StartedAt - terminal.StartedAt).Duration() <= StartTolerance))
            {
                continue;
            }

            // A session launched once the next new Codex terminal in this folder may have started is that one's, so the
            // windows never overlap.
            var next = unmatched.FirstOrDefault(t => t.ProjectDirectory == terminal.ProjectDirectory && t.StartedAt > terminal.StartedAt);
            var session = launches
                .Where(l => l.Agent == AgentKind.Codex && l.Directory == terminal.ProjectDirectory
                    && l.StartedAt >= terminal.StartedAt - StartTolerance
                    && (next is null || l.StartedAt < next.StartedAt - StartTolerance)
                    && !taken.Contains(l.SessionId))
                .OrderBy(l => l.StartedAt)
                .FirstOrDefault();
            if (session is not null)
            {
                taken.Add(session.SessionId);
                found[terminal.Id] = session.SessionId;
            }
        }

        return [.. terminals.Select(t => found.TryGetValue(t.Id, out var session) ? t with { SessionId = session } : t)];
    }
}
