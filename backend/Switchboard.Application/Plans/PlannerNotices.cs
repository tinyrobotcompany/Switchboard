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
    private readonly HashSet<string> pending = [];

    /// <summary>The planner terminals still to be told.</summary>
    public IReadOnlyCollection<string> Pending
    {
        get
        {
            lock (gate)
            {
                return [.. pending];
            }
        }
    }

    public async Task<NoticeState> RequestAsync(string terminal, CancellationToken cancellationToken)
    {
        var state = await TryAsync(terminal, cancellationToken);
        if (state == NoticeState.Waiting)
        {
            lock (gate)
            {
                pending.Add(terminal);
            }
        }

        return state;
    }

    /// <summary>Tells every pending planner that now waits; forgets those whose terminal ended.</summary>
    public async Task FlushAsync(CancellationToken cancellationToken)
    {
        foreach (var terminal in Pending)
        {
            if (await TryAsync(terminal, cancellationToken) != NoticeState.Waiting)
            {
                lock (gate)
                {
                    pending.Remove(terminal);
                }
            }
        }
    }

    private async Task<NoticeState> TryAsync(string terminal, CancellationToken cancellationToken)
    {
        var owned = (await terminals.ListAsync(cancellationToken)).FirstOrDefault(t => t.Id == terminal);
        if (owned is null)
        {
            return NoticeState.PlannerEnded;
        }

        if (!WaitsForInput(owned.SessionId) || terminals is not ITerminalTyping typing)
        {
            return NoticeState.Waiting;
        }

        return await typing.TypeLineAsync(terminal, Line, cancellationToken) ? NoticeState.Sent : NoticeState.PlannerEnded;
    }

    /// <summary>Its turn has finished, or it asked Simon a question: never at a prompt or while a tool runs.</summary>
    private bool WaitsForInput(string? sessionId) =>
        sessionId is not null
        && sessions.Snapshot().FirstOrDefault(s => s.Id == sessionId) is { CurrentTool: null, Attention.Kind: AttentionKind.Finished or AttentionKind.QuestionToSimon };
}
