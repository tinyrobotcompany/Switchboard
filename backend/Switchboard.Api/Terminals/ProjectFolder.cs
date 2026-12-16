namespace Switchboard.Api.Terminals;

/// <summary>
/// Agents start only in folders inside Simon's home folder (SWB-062, #45). Links are followed first, so a link inside
/// the home folder that points outside it is refused, and the agent starts in the real folder.
/// </summary>
public static class ProjectFolder
{
    /// <summary>How two paths are compared: macOS and Windows ignore case by default, so a folder typed in another case is the same folder there.</summary>
    public static StringComparison PathComparison =>
        OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    /// <summary>The real path of <paramref name="folder"/> when it is an existing folder inside the home folder (or the home folder itself), otherwise null.</summary>
    public static string? InsideHome(string homeDirectory, string folder)
    {
        if (!Path.IsPathFullyQualified(folder))
        {
            return null;
        }

        var comparison = PathComparison;
        var home = RealPath(homeDirectory);
        var real = RealPath(folder);
        return home is not null && real is not null
            && (string.Equals(real, home, comparison) || real.StartsWith(Path.TrimEndingDirectorySeparator(home) + Path.DirectorySeparatorChar, comparison))
            ? real
            : null;
    }

    /// <summary>The most folders offered for one completion.</summary>
    private const int MaxCompletions = 100;

    /// <summary>
    /// The folders that complete <paramref name="typed"/>, as Tab does in a shell (Simon, 2026-12-10): those inside the
    /// folder typed so far whose name starts with the last part typed, in any letter case, written as typed so far plus
    /// their name. Hidden folders only when the last part starts with a dot. Nothing outside the home folder (SWB-062).
    /// </summary>
    public static string[] Completions(string homeDirectory, string typed)
    {
        var endsInSlash = typed.EndsWith(Path.DirectorySeparatorChar) || typed.EndsWith(Path.AltDirectorySeparatorChar);
        var parent = endsInSlash ? typed : Path.GetDirectoryName(typed);
        var start = endsInSlash ? "" : Path.GetFileName(typed);
        if (string.IsNullOrEmpty(parent) || !Path.IsPathFullyQualified(parent))
        {
            return [];
        }

        if (InsideHome(homeDirectory, parent) is not { } real)
        {
            return TowardsHome(homeDirectory, parent, start);
        }

        try
        {
            return [.. new DirectoryInfo(real).EnumerateDirectories()
                .Select(folder => folder.Name)
                .Where(name => name.StartsWith(start, StringComparison.OrdinalIgnoreCase) && (start.StartsWith('.') || !name.StartsWith('.')))
                .Order(StringComparer.OrdinalIgnoreCase)
                .Take(MaxCompletions)
                .Select(name => Path.Combine(parent, name))];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return []; // Unreadable or gone meanwhile: nothing to offer.
        }
    }

    /// <summary>
    /// Above the home folder, the one step towards it whose name starts with <paramref name="start"/>, so
    /// <c>/Users/simon</c> completes to <c>/Users/simonholmes</c> (Simon, 2026-12-11). Nothing beside it is offered,
    /// so no other folder above the home folder is listed. The path is tried as configured and with its links resolved.
    /// </summary>
    private static string[] TowardsHome(string homeDirectory, string parent, string start)
    {
        var comparison = PathComparison;
        var above = Path.TrimEndingDirectorySeparator(Path.GetFullPath(parent));
        var prefix = above.EndsWith(Path.DirectorySeparatorChar) ? above : above + Path.DirectorySeparatorChar;
        return [.. new[] { Path.GetFullPath(homeDirectory), RealPath(homeDirectory) }
            .OfType<string>()
            .Select(Path.TrimEndingDirectorySeparator)
            .Where(home => home.StartsWith(prefix, comparison))
            .Select(home => home[prefix.Length..].Split(Path.DirectorySeparatorChar)[0])
            .Where(step => step.StartsWith(start, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.OrdinalIgnoreCase)
            .Select(step => Path.Combine(parent, step))];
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
        catch (Exception error) when (error is IOException or ArgumentException or NotSupportedException or UnauthorizedAccessException)
        {
            return null; // For example a loop of links, a character no path may hold, or a folder that cannot be read.
        }
    }
}
