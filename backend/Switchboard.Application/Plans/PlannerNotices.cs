using Switchboard.Application.Sessions;
using Switchboard.Application.Terminals;
using Switchboard.Domain.Sessions;

namespace Switchboard.Application.Plans;

/// <summary>What became of the notice for one send.</summary>
public enum NoticeState
{
    /// <summary>The planner waited for input and got the line.</summary>
    Sent,

    /// <summary>The planner is busy, at a prompt, or not matched to its session yet: it gets the line once it waits.</summary>
    Waiting,

    /// <summary>Its terminal has ended: the replies stay on disk for when it starts again.</summary>
    PlannerEnded,
}

/// <summary>
/// Tells a planner that Simon replied in the Plan tab (ADR-0011): always the same fixed line, never anything Simon
/// typed, only into the plan's own Switchboard-owned terminal, and only while its agent waits for input, so it is never
/// typed into a permission prompt or over work in progress. A planner that is not waiting gets it once it waits, once,
/// however many sends arrived meanwhile: it reads every reply in the folder.
/// </summary>
public sealed class PlannerNotices(ITerminalHost terminals, SessionCatalog sessions)
{
    public const string Line = "Simon replied in the Plan tab. Read the plan state file.";

    private readonly Lock gate = new();

    // Each terminal still to be told, with how many sends asked since: a send that arrives while one is being told
    // keeps it pending, so the planner is told again after the files that send wrote.
    private readonly Dictionary<string, int> pending = [];

    // The terminals being told now: one notice at a time per planner (R9).
    private readonly HashSet<string> telling = [];

    // When the line was last typed into each terminal: its session must have an update newer than that before the
    // line is typed again, never evidence older than Switchboard's own line (R14).
    private readonly Dictionary<string, DateTimeOffset> typedAt = [];

    /// <summary>The planner terminals still to be told.</summary>
    public IReadOnlyCollection<string> Pending
    {
        get
        {
            lock (gate)
            {
                return [.. pending.Keys];
            }
        }
    }

    public async Task<NoticeState> RequestAsync(string terminal, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            pending[terminal] = pending.GetValueOrDefault(terminal) + 1;
        }

        return await TellAsync(terminal, cancellationToken);
    }

    /// <summary>Tells every pending planner that now waits; forgets those whose terminal ended. One failure never stops the rest.</summary>
    public async Task FlushAsync(CancellationToken cancellationToken)
    {
        foreach (var terminal in Pending)
        {
            await TellAsync(terminal, cancellationToken);
        }
    }

    private async Task<NoticeState> TellAsync(string terminal, CancellationToken cancellationToken)
    {
        int asked;
        lock (gate)
        {
            if (!telling.Add(terminal))
            {
                return NoticeState.Waiting; // Being told now; still pending if this send came after (R9).
            }

            asked = pending.GetValueOrDefault(terminal);
        }

        var state = NoticeState.Waiting;
        try
        {
            state = await TryAsync(terminal, cancellationToken);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            state = NoticeState.Waiting; // The answers are saved; it is tried again (R5, R9).
        }
        finally
        {
            lock (gate)
            {
                telling.Remove(terminal);
                if (state != NoticeState.Waiting && pending.TryGetValue(terminal, out var now) && now == asked)
                {
                    pending.Remove(terminal);
                }
            }
        }

        return state;
    }

    private async Task<NoticeState> TryAsync(string terminal, CancellationToken cancellationToken)
    {
        var owned = (await terminals.ListAsync(cancellationToken)).FirstOrDefault(t => t.Id == terminal);
        if (owned is null)
        {
            return NoticeState.PlannerEnded;
        }

        DateTimeOffset? lastTyped;
        lock (gate)
        {
            lastTyped = typedAt.TryGetValue(terminal, out var at) ? at : null;
        }

        if (!WaitsForInput(owned.SessionId, lastTyped) || terminals is not ITerminalTyping typing)
        {
            return NoticeState.Waiting;
        }

        var typingAt = DateTimeOffset.UtcNow;
        if (!await typing.TypeLineAsync(terminal, Line, cancellationToken))
        {
            return NoticeState.PlannerEnded;
        }

        lock (gate)
        {
            typedAt[terminal] = typingAt;
        }

        return NoticeState.Sent;
    }

    /// <summary>
    /// Its turn has finished: never while a tool runs, at a permission prompt, or in a question dialog (R8), where the
    /// line and Enter would pick an answer for Simon.
    /// </summary>
    private bool WaitsForInput(string? sessionId, DateTimeOffset? lastTyped) =>
        sessionId is not null
        && sessions.Snapshot().FirstOrDefault(s => s.Id == sessionId) is { CurrentTool: null, Attention.Kind: AttentionKind.Finished } session
        && (lastTyped is null || session.LastActivityAt > lastTyped);
}
