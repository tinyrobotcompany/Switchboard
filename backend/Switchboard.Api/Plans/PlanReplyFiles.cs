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

        var made = new List<string>();
        (ReplyFilesOutcome, string?) result = (ReplyFilesOutcome.Written, null);
        foreach (var (name, json) in files)
        {
            var final = Path.Combine(folder, name);
            var temporary = Path.Combine(folder, $".{Guid.NewGuid():N}.tmp");
            try
            {
                using (var stream = new FileStream(temporary, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = PrivateFile }))
                {
                    stream.Write(System.Text.Encoding.UTF8.GetBytes(json));
                    stream.Flush(flushToDisk: true);
                }

                move(temporary, final);
                made.Add(final);
            }
            catch (IOException) when (File.Exists(final))
            {
                result = (ReplyFilesOutcome.AlreadyThere, name); // Sent before, from this or another tab.
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                result = (ReplyFilesOutcome.Failed, null);
            }
            finally
            {
                Remove(temporary);
            }

            if (result.Item1 != ReplyFilesOutcome.Written)
            {
                made.ForEach(Remove);
                break;
            }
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
