namespace Switchboard.Infrastructure.Claude;

/// <summary>
/// Claude Code line types that Switchboard knows but does not use (docs/spike/session-formats.md). They
/// count as ignored, not unrecognised.
/// </summary>
internal static class ClaudeLineTypes
{
    private static readonly HashSet<string> Ignored = new(StringComparer.Ordinal)
    {
        "attachment",
        "atis-latch",
        "cost-state",
        "data-flow-records",
        "derived-from",
        "last-prompt",
        "mode",
        "permission-mode",
        "queue-operation",
        "session-owner",
        "summary",
        "tools-used",
        "system/away_summary",
        "system/compact_boundary",
        "system/informational",
        "system/stop_hook_summary",
    };

    // Families of internal types: api-request, api-request-shape, api-request-blob, file-history-snapshot, …
    private static readonly string[] IgnoredFamilies = ["api-request", "file-history-"];

    public static bool IsIgnored(string lineType) =>
        Ignored.Contains(lineType) || IgnoredFamilies.Any(family => lineType.StartsWith(family, StringComparison.Ordinal));
}
