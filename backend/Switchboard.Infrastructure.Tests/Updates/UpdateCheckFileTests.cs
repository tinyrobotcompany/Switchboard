using Switchboard.Application.Updates;
using Switchboard.Infrastructure.Updates;

namespace Switchboard.Infrastructure.Tests.Updates;

[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
public sealed class UpdateCheckFileTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("switchboard-update-check-").FullName;

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Fact]
    public void A_check_is_kept_in_the_state_directory_and_read_back()
    {
        var state = Path.Combine(root, "state");
        var record = new UpdateCheckRecord(new DateTimeOffset(2026, 12, 9, 8, 0, 0, TimeSpan.Zero), "0.24.0");

        Assert.True(new UpdateCheckFile(state).TryWrite(record));

        Assert.Equal(record, new UpdateCheckFile(state).Read()); // A later start reads it.
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Path.Combine(state, UpdateCheckFile.FileName)));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(state));
    }

    [Fact]
    public void A_check_that_found_no_release_is_kept_too()
    {
        var record = new UpdateCheckRecord(new DateTimeOffset(2026, 12, 9, 8, 0, 0, TimeSpan.Zero), null);

        Assert.True(new UpdateCheckFile(root).TryWrite(record));

        Assert.Equal(record, new UpdateCheckFile(root).Read());
    }

    [Fact]
    public void A_state_directory_that_cannot_be_written_is_reported_not_thrown()
    {
        var blocked = Path.Combine(root, "a-file");
        File.WriteAllText(blocked, "not a folder");

        Assert.False(new UpdateCheckFile(Path.Combine(blocked, "state")).TryWrite(new UpdateCheckRecord(DateTimeOffset.UnixEpoch, null)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("""{"latest":"0.24.0"}""")]
    [InlineData("[]")]
    public void A_missing_or_unreadable_file_means_no_check_yet(string? content)
    {
        if (content is not null)
        {
            File.WriteAllText(Path.Combine(root, UpdateCheckFile.FileName), content);
        }

        Assert.Null(new UpdateCheckFile(root).Read());
    }
}
