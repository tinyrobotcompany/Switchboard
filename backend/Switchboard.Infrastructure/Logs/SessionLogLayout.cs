using System.Text.RegularExpressions;

namespace Switchboard.Infrastructure.Logs;

/// <summary>Finds the session log files under the Claude and Codex roots. It only lists and never reads.</summary>
internal static partial class SessionLogLayout
{
    private static readonly EnumerationOptions OneLevel = new() { IgnoreInaccessible = true, RecurseSubdirectories = false };

    /// <summary>
    /// Claude main sessions sit directly in a project folder. Sub-agent logs live deeper, under
    /// <c>&lt;session&gt;/subagents/</c>, so they are never listed (sub-agents are issue #30).
    /// </summary>
    public static IEnumerable<(SessionLogFile File, FileInfo Info)> ClaudeMainSessions(string root)
    {
        foreach (var project in Children(root, d => d.EnumerateDirectories("*", OneLevel)))
        {
            if (project.Name == "subagents")
            {
                continue;
            }

            foreach (var info in Children(project.FullName, d => d.EnumerateFiles("*.jsonl", OneLevel)))
            {
                yield return (new SessionLogFile(info.FullName, Path.GetFileNameWithoutExtension(info.Name), SessionLogKind.ClaudeMainSession), info);
            }
        }
    }

    /// <summary>Codex rollouts in <c>YYYY/MM/DD</c> folders; the session id is the UUID that ends the file name.</summary>
    public static IEnumerable<(SessionLogFile File, FileInfo Info)> CodexRollouts(string root)
    {
        foreach (var year in Folders(root, digits: 4))
        {
            foreach (var month in Folders(year.FullName, digits: 2))
            {
                foreach (var day in Folders(month.FullName, digits: 2))
                {
                    foreach (var info in Children(day.FullName, d => d.EnumerateFiles("rollout-*.jsonl", OneLevel)))
                    {
                        if (RolloutName().Match(info.Name) is { Success: true } match)
                        {
                            yield return (new SessionLogFile(info.FullName, match.Groups["id"].Value, SessionLogKind.CodexRollout), info);
                        }
                    }
                }
            }
        }
    }

    /// <summary>The sub-folders named by exactly <paramref name="digits"/> digits, such as a year or a month.</summary>
    private static IReadOnlyList<DirectoryInfo> Folders(string parent, int digits) =>
        Children(parent, d => d.EnumerateDirectories("*", OneLevel))
            .Where(folder => folder.Name.Length == digits && folder.Name.All(char.IsAsciiDigit))
            .ToList();

    /// <summary>Lists one folder in full, or nothing when it is missing, removed meanwhile or unreadable.</summary>
    private static IReadOnlyList<T> Children<T>(string folder, Func<DirectoryInfo, IEnumerable<T>> list)
    {
        try
        {
            return [.. list(new DirectoryInfo(folder))];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    [GeneratedRegex(@"^rollout-.+-(?<id>[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})\.jsonl$")]
    private static partial Regex RolloutName();
}
