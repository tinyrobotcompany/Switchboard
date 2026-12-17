using System.Runtime.Versioning;

namespace Switchboard.Api.Plans;

/// <summary>How a send's reply files were written.</summary>
public enum ReplyFilesOutcome
{
    Written,
    AlreadyThere,
    Failed,
}

/// <summary>
/// Writes the reply files of one send whole or not at all (APB10, APB18): each to a private temporary file first, then
/// moved to its final name without ever replacing a file, so the planner never reads half a reply and a name already
/// taken is never overwritten. On any failure the files this send made are removed, and only those.
/// </summary>
[UnsupportedOSPlatform("windows")]
public static class PlanReplyFiles
{
    private const UnixFileMode FolderMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private const UnixFileMode PrivateFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    /// <param name="folder">The plan's replies folder, made private if it is not there yet.</param>
    /// <param name="files">Each file's plain name and content, in the order they are written.</param>
    /// <param name="move">Moves a temporary file to its final name, refusing a name already taken; a test can make it fail.</param>
    /// <returns>The outcome, and for <see cref="ReplyFilesOutcome.AlreadyThere"/> the name already taken.</returns>
    public static (ReplyFilesOutcome Outcome, string? Name) Write(string folder, IReadOnlyList<(string Name, string Json)> files, Action<string, string>? move = null)
    {
        move ??= (from, to) => File.Move(from, to, overwrite: false);
        try
        {
            Directory.CreateDirectory(folder, FolderMode);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return (ReplyFilesOutcome.Failed, null);
        }

        // Every file is written first, under a hidden name the planner never reads; only then are they moved in, comments
        // before the reply that acts, so the planner never finds a decision whose comments are not all in place (APB18).
        var staged = new List<(string Name, string Temporary)>();
        var made = new List<string>();
        (ReplyFilesOutcome, string?) result = (ReplyFilesOutcome.Written, null);
        try
        {
            foreach (var (name, json) in files)
            {
                var temporary = Path.Combine(folder, $".{Guid.NewGuid():N}.tmp");
                staged.Add((name, temporary));
                using var stream = new FileStream(temporary, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = PrivateFile });
                stream.Write(System.Text.Encoding.UTF8.GetBytes(json));
                stream.Flush(flushToDisk: true);
            }

            // A decision whose name is taken is found before any comment is moved in, so the planner never reads a
            // comment of a send that then fails for that reason (APB18).
            if (staged.FirstOrDefault(file => !file.Name.StartsWith("comment-", StringComparison.Ordinal)
                    && Path.Exists(Path.Combine(folder, file.Name))) is { Name: { } taken })
            {
                result = (ReplyFilesOutcome.AlreadyThere, taken);
                return result;
            }

            foreach (var (name, temporary) in staged.OrderBy(file => file.Name.StartsWith("comment-", StringComparison.Ordinal) ? 0 : 1))
            {
                var final = Path.Combine(folder, name);
                try
                {
                    move(temporary, final);
                    made.Add(final);
                }
                catch (IOException) when (File.Exists(final))
                {
                    result = (ReplyFilesOutcome.AlreadyThere, name); // Sent before, from this or another tab.
                    break;
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            result = (ReplyFilesOutcome.Failed, null);
        }
        finally
        {
            staged.ForEach(file => Remove(file.Temporary));
        }

        if (result.Item1 != ReplyFilesOutcome.Written)
        {
            made.ForEach(Remove);
        }

        return result;
    }

    private static void Remove(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Best effort: the first failure is the one reported.
        }
    }
}
