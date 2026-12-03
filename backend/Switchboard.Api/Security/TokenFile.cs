using System.Text;

namespace Switchboard.Api.Security;

/// <summary>Writes the start-up token to &lt;state directory&gt;/token, readable by the owner only (ADR-0004 §2).</summary>
public static class TokenFile
{
    public const string FileName = "token";

    private const UnixFileMode OwnerOnlyDirectory = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private const UnixFileMode OwnerOnlyFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    /// <summary>
    /// Creates the directory if needed and sets it to 0700, then replaces the token file atomically with a new
    /// 0600 file, so an older file with wider permissions never holds the new token. Returns the file path.
    /// </summary>
    public static string Write(string stateDirectory, string token)
    {
        if (OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Switchboard keeps its token with Unix file modes (macOS).");
        }

        var directory = Path.GetFullPath(stateDirectory);
        Directory.CreateDirectory(directory, OwnerOnlyDirectory);
        File.SetUnixFileMode(directory, OwnerOnlyDirectory);

        var path = Path.Combine(directory, FileName);
        var staging = Path.Combine(directory, $".{FileName}.{Guid.NewGuid():N}");
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = OwnerOnlyFile };
            using (var stream = new FileStream(staging, options))
            {
                stream.Write(Encoding.ASCII.GetBytes(token));
                stream.Flush(flushToDisk: true);
            }

            File.SetUnixFileMode(staging, OwnerOnlyFile);
            File.Move(staging, path, overwrite: true);
        }
        finally
        {
            File.Delete(staging);
        }

        return path;
    }
}
