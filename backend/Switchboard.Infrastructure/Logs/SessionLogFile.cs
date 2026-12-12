using Switchboard.Domain.Sessions;
using Switchboard.Infrastructure.Claude;
using Switchboard.Infrastructure.Codex;

namespace Switchboard.Infrastructure.Logs;

internal enum SessionLogKind
{
    ClaudeMainSession,
    ClaudeSubAgent,
    CodexRollout,
}

/// <summary>
/// A session log file found under one of the roots, with the session it belongs to; for a Claude sub-agent's log,
/// also which sub-agent it is (issue #30).
/// </summary>
internal sealed record SessionLogFile(string Path, string SessionId, SessionLogKind Kind, SubAgentLog? SubAgent = null)
{
    /// <summary>A fresh reader, which starts from the first line of the file.</summary>
    public Func<string, IReadOnlyList<SessionEvent>> NewReader() => Kind switch
    {
        SessionLogKind.ClaudeMainSession => new ClaudeTranscriptReader(SessionId).Read,
        SessionLogKind.ClaudeSubAgent => new ClaudeSubAgentReader(SessionId, SubAgent!, ReadMeta).Read,
        SessionLogKind.CodexRollout => new CodexRolloutReader(SessionId).Read,
        _ => throw new ArgumentOutOfRangeException(nameof(Kind), Kind, "Unknown session log kind."),
    };

    /// <summary>A sub-agent's <c>agent-&lt;id&gt;.meta.json</c>, beside its log; null until it is written.</summary>
    private string? ReadMeta()
    {
        var meta = System.IO.Path.ChangeExtension(Path, ".meta.json");
        return File.Exists(meta) ? File.ReadAllText(meta) : null;
    }
}
