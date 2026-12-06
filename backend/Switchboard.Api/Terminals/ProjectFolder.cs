namespace Switchboard.Api.Terminals;

/// <summary>
/// Agents start only in folders inside Simon's home folder (SWB-062, #45). Links are followed first, so a link inside
/// the home folder that points outside it is refused, and the agent starts in the real folder.
/// </summary>
public static class ProjectFolder
{
    /// <summary>The real path of <paramref name="folder"/> when it is an existing folder inside the home folder (or the home folder itself), otherwise null.</summary>
    public static string? InsideHome(string homeDirectory, string folder)
    {
        if (!Path.IsPathFullyQualified(folder))
        {
            return null;
        }

        var home = RealPath(homeDirectory);
        var real = RealPath(folder);
        return home is not null && real is not null
            && (real == home || real.StartsWith(Path.TrimEndingDirectorySeparator(home) + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            ? real
            : null;
    }

    /// <summary>The path with every link resolved and no <c>.</c> or <c>..</c>, or null when a part is not an existing folder.</summary>
    private static string? RealPath(string path)
    {
        try
        {
            var full = Path.GetFullPath(path);
            var current = Path.GetPathRoot(full)!;
            foreach (var part in full[current.Length..].Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
            {
                var next = new DirectoryInfo(Path.Combine(current, part));
                if (!next.Exists)
                {
                    return null;
                }

                // A link's target may itself sit under links, so it is resolved in turn.
                current = next.LinkTarget is null ? next.FullName : RealPath(next.ResolveLinkTarget(returnFinalTarget: true)!.FullName);
                if (current is null)
                {
                    return null;
                }
            }

            return current;
        }
        catch (IOException)
        {
            return null; // For example a loop of links.
        }
    }
}
