using Switchboard.Domain.Sessions;
using Switchboard.Infrastructure.Claude;
using Switchboard.Infrastructure.Codex;

namespace Switchboard.Infrastructure.Logs;

internal enum SessionLogKind
{
    ClaudeMainSession,
    ClaudeSubAgent,
    CodexRollout,
    CodexSubAgent,
}

/// <summary>
/// Reads a log line by line; <see cref="Refresh"/>, when set, gives what changed beside the log without a new line,
/// such as a sub-agent's meta file.
/// </summary>
internal sealed record LogReader(Func<string, IReadOnlyList<SessionEvent>> Read, Func<IReadOnlyList<SessionEvent>>? Refresh = null);

/// <summary>
/// A session log file found under one of the roots, with the session it belongs to; for a Claude sub-agent's log,
/// also which sub-agent it is (issue #30).
/// </summary>
internal sealed record SessionLogFile(string Path, string SessionId, SessionLogKind Kind, SubAgentLog? SubAgent = null, string? ParentAgentId = null)
{
    /// <summary>A fresh reader, which starts from the first line of the file.</summary>
    public LogReader NewReader()
    {
        switch (Kind)
        {
            case SessionLogKind.ClaudeMainSession:
                return new LogReader(new ClaudeTranscriptReader(SessionId).Read);
            case SessionLogKind.ClaudeSubAgent:
                var agent = new ClaudeSubAgentReader(SessionId, SubAgent!, ReadMeta);
                return new LogReader(agent.Read, agent.Refresh);
            case SessionLogKind.CodexSubAgent:
                return new LogReader(new CodexSubAgentReader(SessionId, SubAgent!.AgentId, ParentAgentId).Read);
            case SessionLogKind.CodexRollout:
                return new LogReader(new CodexRolloutReader(SessionId).Read);
            default:
                throw new ArgumentOutOfRangeException(nameof(Kind), Kind, "Unknown session log kind.");
        }
    }

    /// <summary>A sub-agent's <c>agent-&lt;id&gt;.meta.json</c>, beside its log; null until it is written.</summary>
    private string? ReadMeta()
    {
        var meta = System.IO.Path.ChangeExtension(Path, ".meta.json");
        return File.Exists(meta) ? File.ReadAllText(meta) : null;
    }
}
