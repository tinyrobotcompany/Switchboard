using Switchboard.Domain.Sessions;
using Switchboard.Infrastructure.Claude;
using Switchboard.Infrastructure.Codex;

namespace Switchboard.Infrastructure.Logs;

internal enum SessionLogKind
{
    ClaudeMainSession,
    CodexRollout,
}

/// <summary>A session log file found under one of the roots, with the session it belongs to.</summary>
internal sealed record SessionLogFile(string Path, string SessionId, SessionLogKind Kind)
{
    /// <summary>A fresh reader, which starts from the first line of the file.</summary>
    public Func<string, IReadOnlyList<SessionEvent>> NewReader() => Kind switch
    {
        SessionLogKind.ClaudeMainSession => new ClaudeTranscriptReader(SessionId).Read,
        SessionLogKind.CodexRollout => new CodexRolloutReader(SessionId).Read,
        _ => throw new ArgumentOutOfRangeException(nameof(Kind), Kind, "Unknown session log kind."),
    };
}
