using System.Collections.Concurrent;

namespace Switchboard.Infrastructure.Git;

/// <summary>
/// Where a folder sits in Git: the top of its working tree (a worktree's own folder), the main repository it belongs
/// to, and the checked-out branch, or null for a detached HEAD.
/// </summary>
public sealed record GitLocation(string WorkingTree, string Repository, string? Branch);

/// <summary>
/// Finds the Git repository of a folder from the files Git keeps, without running Git: the nearest <c>.git</c> folder,
/// or a worktree's <c>.git</c> file pointing at its folder in the main repository. Each folder is looked up once,
/// since logs name the same folders on line after line.
/// </summary>
public sealed class GitLocator
{
    private const string GitDirPrefix = "gitdir:";
    private const string BranchPrefix = "ref: refs/heads/";

    // Where each folder sits is looked up once; the branch is read on every call, since agents switch branches.
    private readonly ConcurrentDictionary<string, Place?> placed = new(StringComparer.Ordinal);

    /// <summary>The Git location of <paramref name="folder"/>, or null when it is not in a repository.</summary>
    public GitLocation? Locate(string folder) =>
        Path.IsPathFullyQualified(folder) && placed.GetOrAdd(folder, Find) is { } place
            ? new GitLocation(place.WorkingTree, place.Repository, Branch(place.GitDirectory))
            : null;

    /// <summary>A working tree, its main repository, and the folder holding its HEAD.</summary>
    private sealed record Place(string WorkingTree, string Repository, string GitDirectory);

    private static Place? Find(string folder)
    {
        try
        {
            for (var current = new DirectoryInfo(folder); current is not null; current = current.Parent)
            {
                var dotGit = Path.Combine(current.FullName, ".git");
                if (Directory.Exists(dotGit))
                {
                    return new Place(current.FullName, current.FullName, dotGit);
                }

                if (File.Exists(dotGit))
                {
                    return Worktree(current.FullName, dotGit);
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // A folder that cannot be read is treated as outside any repository.
        }

        return null;
    }

    /// <summary>A linked worktree: <c>.git</c> holds <c>gitdir: &lt;repository&gt;/.git/worktrees/&lt;name&gt;</c>.</summary>
    private static Place? Worktree(string workingTree, string dotGitFile)
    {
        var line = File.ReadLines(dotGitFile).FirstOrDefault()?.Trim();
        if (line is null || !line.StartsWith(GitDirPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        var gitDirectory = Path.GetFullPath(line[GitDirPrefix.Length..].Trim(), workingTree);
        var commonFile = Path.Combine(gitDirectory, "commondir");
        // The shared .git folder: named in commondir, or two levels up from .git/worktrees/<name>.
        var common = File.Exists(commonFile)
            ? Path.GetFullPath(File.ReadAllText(commonFile).Trim(), gitDirectory)
            : Path.GetFullPath(Path.Combine(gitDirectory, "..", ".."));
        var repository = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(common));
        return repository is null ? null : new Place(workingTree, repository, gitDirectory);
    }

    private static string? Branch(string gitDirectory)
    {
        var head = Path.Combine(gitDirectory, "HEAD");
        string? line;
        try
        {
            line = File.Exists(head) ? File.ReadLines(head).FirstOrDefault()?.Trim() : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        return line is not null && line.StartsWith(BranchPrefix, StringComparison.Ordinal) ? line[BranchPrefix.Length..] : null;
    }
}
