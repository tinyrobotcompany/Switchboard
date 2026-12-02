namespace Switchboard.Infrastructure.Claude;

/// <summary>Recognises user-role text that Claude Code wrote itself rather than Simon.</summary>
internal static class UserText
{
    // Wrappers around slash commands, local command output, reminders and background-task notices.
    private static readonly string[] InjectedPrefixes =
    [
        "<command-name>",
        "<command-message>",
        "<command-args>",
        "<local-command-stdout>",
        "<local-command-stderr>",
        "<local-command-caveat>",
        "<bash-input>",
        "<bash-stdout>",
        "<bash-stderr>",
        "<system-reminder>",
        "<task-notification>",
        "<user-memory-input>",
    ];

    private const string InterruptionPrefix = "[Request interrupted by user";

    public static bool IsInjected(string text)
    {
        var start = text.TrimStart();
        return InjectedPrefixes.Any(prefix => start.StartsWith(prefix, StringComparison.Ordinal));
    }

    /// <summary>Simon stopped the turn (Escape), which Claude Code records as a user line.</summary>
    public static bool IsInterruption(string text) =>
        text.TrimStart().StartsWith(InterruptionPrefix, StringComparison.Ordinal);
}
