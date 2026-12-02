namespace Switchboard.Domain.Sessions;

/// <summary>Splits a working directory into its project and, inside a Git worktree, the worktree path.</summary>
internal static class WorkingDirectory
{
    // Worktrees made by the operating model (.worktrees/) and by Claude Code (.claude/worktrees/).
    private static readonly string[] WorktreeFolders = ["/.worktrees/", "/.claude/worktrees/"];

    public static (string Project, string? Worktree) Split(string directory)
    {
        foreach (var folder in WorktreeFolders)
        {
            var index = directory.IndexOf(folder, StringComparison.Ordinal);
            if (index > 0)
            {
                return (directory[..index], directory);
            }
        }

        return (directory, null);
    }
}
