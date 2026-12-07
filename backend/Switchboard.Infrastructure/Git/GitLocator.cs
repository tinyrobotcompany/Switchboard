using System.Collections.Concurrent;

namespace Switchboard.Infrastructure.Git;

/// <summary>
/// Where a folder sits in Git: the top of its working tree (a worktree's own folder), the main repository it belongs
/// to, and the checked-out branch, or null for a detached HEAD.
/// </summary>
public sealed record GitLocation(string WorkingTree, string Repository, string? Branch);

/// <summary>
/// Finds the Git repository of a folder from the files Git keeps, without running Git: the nearest <c>.git</c> folder,
/// or a worktree's <c>.git</c> file pointing at its folder in the main repository. Each folder found in a repository
/// is looked up once, since logs name the same folders on line after line.
/// </summary>
public sealed class GitLocator
{
    private const string GitDirPrefix = "gitdir:";
    private const string BranchPrefix = "ref: refs/heads/";

    // Where each folder sits is looked up once; the branch is read on every call, since agents switch branches. A
    // folder outside any repository is looked up again each time, since an agent may run git init there.
    private readonly ConcurrentDictionary<string, Place> placed = new(StringComparer.Ordinal);

    /// <summary>The Git location of <paramref name="folder"/>, or null when it is not in a repository.</summary>
    public GitLocation? Locate(string folder)
    {
        if (!Path.IsPathFullyQualified(folder))
        {
            return null;
        }

        if (!placed.TryGetValue(folder, out var place))
        {
            place = Find(folder);
            if (place is null)
            {
                return null;
            }

            placed[folder] = place;
        }

        return new GitLocation(place.WorkingTree, place.Repository, Branch(place.GitDirectory));
    }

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
        if (!Directory.Exists(gitDirectory))
        {
            return null; // Points nowhere: not a repository.
        }

        // A linked worktree shares the .git folder named in its commondir, or the one its gitdir sits in
        // (<repository>/.git/worktrees/<name>). Any other .git file, such as a submodule's or a separate Git folder,
        // makes the folder a repository of its own.
        var commonFile = Path.Combine(gitDirectory, "commondir");
        var parent = Directory.GetParent(gitDirectory);
        var common = File.Exists(commonFile) ? Path.GetFullPath(File.ReadAllText(commonFile).Trim(), gitDirectory)
            : parent is { Name: "worktrees" } ? parent.Parent?.FullName
            : null;
        if (common is null)
        {
            return new Place(workingTree, workingTree, gitDirectory);
        }

        var repository = Directory.Exists(common) ? Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(common)) : null;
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
