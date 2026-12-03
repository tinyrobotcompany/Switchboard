namespace Switchboard.Infrastructure.Logs;

/// <summary>Where <see cref="SessionLogFollower"/> looks for session logs, and how often.</summary>
public sealed record SessionLogFollowerOptions
{
    private static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>Claude Code main sessions: <c>&lt;root&gt;/&lt;project&gt;/&lt;session id&gt;.jsonl</c>.</summary>
    public string ClaudeProjectsRoot { get; init; } = Path.Combine(Home, ".claude", "projects");

    /// <summary>Codex sessions: <c>&lt;root&gt;/YYYY/MM/DD/rollout-&lt;timestamp&gt;-&lt;uuid&gt;.jsonl</c>.</summary>
    public string CodexSessionsRoot { get; init; } = Path.Combine(Home, ".codex", "sessions");

    /// <summary>How often the roots are checked even without a file-system notification.</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>At start-up, only files written within this window are read (PRD start-up target).</summary>
    public TimeSpan StartupWindow { get; init; } = TimeSpan.FromHours(24);

    /// <summary>A line longer than this is not kept: it becomes an unrecognised line without its content.</summary>
    public long MaxLineBytes { get; init; } = 64L * 1024 * 1024;
}
