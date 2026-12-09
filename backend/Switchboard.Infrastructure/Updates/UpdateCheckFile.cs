using System.Text.Json;
using Switchboard.Application.Updates;

namespace Switchboard.Infrastructure.Updates;

/// <summary>
/// Keeps the last update check in &lt;state directory&gt;/update-check.json, so the once-a-day limit holds across
/// restarts. A missing or unreadable file means no check yet.
/// </summary>
public sealed class UpdateCheckFile(string stateDirectory) : IUpdateCheckStore
{
    public const string FileName = "update-check.json";

    private const UnixFileMode OwnerOnlyDirectory = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private const UnixFileMode OwnerOnlyFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private string Path => System.IO.Path.Combine(System.IO.Path.GetFullPath(stateDirectory), FileName);

    public UpdateCheckRecord? Read()
    {
        try
        {
            var saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(Path), Json);
            return saved?.CheckedAt is { } checkedAt ? new UpdateCheckRecord(checkedAt, saved.Latest) : null;
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public bool TryWrite(UpdateCheckRecord record)
    {
        if (OperatingSystem.IsWindows())
        {
            return false; // Switchboard keeps its state with Unix file modes (macOS).
        }

        try
        {
            Write(record);
            return true;
        }
        catch (Exception unwritable) when (unwritable is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private void Write(UpdateCheckRecord record)
    {
        var directory = System.IO.Path.GetDirectoryName(Path)!;
        Directory.CreateDirectory(directory, OwnerOnlyDirectory);
        File.SetUnixFileMode(directory, OwnerOnlyDirectory);
        var staging = System.IO.Path.Combine(directory, $".{FileName}.{Guid.NewGuid():N}");
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = OwnerOnlyFile };
            using (var stream = new FileStream(staging, options))
            {
                JsonSerializer.Serialize(stream, new Saved(record.CheckedAt, record.Latest), Json);
            }

            File.Move(staging, Path, overwrite: true);
        }
        finally
        {
            File.Delete(staging);
        }
    }

    private sealed record Saved(DateTimeOffset? CheckedAt, string? Latest);
}
