namespace Switchboard.Api.Plans;

/// <summary>
/// A new repository's folder, made only where nothing is (#170 review). An empty folder is made beside it and moved into
/// place: the move is refused onto a link and onto a folder holding anything, so a folder or link that appeared after
/// the form was checked is never taken for one Switchboard made. (rename(2) may replace a folder made empty in the same
/// instant; nothing in it can be lost.)
/// </summary>
public static class NewFolder
{
    /// <summary>Makes <paramref name="path"/> as a new empty folder; false when something is already there.</summary>
    public static bool TryCreate(string path)
    {
        var parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(path))!;
        var staged = Path.Combine(parent, $".switchboard-new-{Guid.NewGuid():N}");
        Directory.CreateDirectory(staged);
        try
        {
            if (File.Exists(path) || Directory.Exists(path) || new FileInfo(path).LinkTarget is not null)
            {
                return false;
            }

            Directory.Move(staged, path);
            return true;
        }
        catch (IOException) when (File.Exists(path) || Directory.Exists(path) || new FileInfo(path).LinkTarget is not null)
        {
            return false; // Something arrived there first. Any other failure is reported as itself.
        }
        finally
        {
            if (Directory.Exists(staged))
            {
                Directory.Delete(staged);
            }
        }
    }
}
