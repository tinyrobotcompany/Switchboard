using System.Runtime.Versioning;
using Switchboard.Api.Plans;

namespace Switchboard.Api.Tests.Plans;

/// <summary>
/// The reply files of one send are written whole or not at all: each by exclusive create, private to Simon, and a failure
/// part way removes only the files this send made (APB10, APB18). The move is the seam a test can make fail.
/// </summary>
[UnsupportedOSPlatform("windows")]
public sealed class PlanReplyFilesTests : IDisposable
{
    private readonly PlanStateFolder state = new(); // Inside the repository's .artifacts, as every plan test.

    private string folder => Path.Combine(state.Plans, "replies");

    public void Dispose() => state.Dispose();

    private IEnumerable<string> Entries => Directory.Exists(folder) ? Directory.EnumerateFileSystemEntries(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal)! : [];

    [Fact]
    public void Every_file_of_a_send_is_written_private() // APB10
    {
        var result = PlanReplyFiles.Write(folder, [("comment-1-0000000a.json", "{\"a\":1}"), ("A1-r31.json", "{\"b\":2}")]);

        Assert.Equal((ReplyFilesOutcome.Written, (string?)null), result);
        Assert.Equal(["A1-r31.json", "comment-1-0000000a.json"], Entries);
        Assert.Equal("{\"b\":2}", File.ReadAllText(Path.Combine(folder, "A1-r31.json")));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Path.Combine(folder, "A1-r31.json")));
    }

    [Fact]
    public void A_failure_part_way_removes_the_files_this_send_made_and_nothing_else() // APB18
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "comment-0-ffffffff.json"), "{\"earlier\":true}"); // Another send's file.
        var moved = new List<string>();
        void Move(string from, string to)
        {
            if (moved.Count == 1)
            {
                throw new IOException("disk full"); // The second file fails after the first is in place.
            }

            File.Move(from, to, overwrite: false);
            moved.Add(Path.GetFileName(to));
        }

        var result = PlanReplyFiles.Write(folder, [("comment-1-0000000a.json", "{}"), ("A1-r31.json", "{}")], Move);

        Assert.Equal(ReplyFilesOutcome.Failed, result.Outcome);
        Assert.Equal(["comment-1-0000000a.json"], moved); // It was really written before the failure ...
        Assert.Equal(["comment-0-ffffffff.json"], Entries); // ... and is gone again, with no temporary left; the other send's file stays.
    }

    [Fact]
    public void Every_file_is_written_before_any_is_moved_and_a_decision_is_moved_last() // APB18: the planner may read meanwhile
    {
        var moved = new List<string>();
        void Move(string from, string to)
        {
            if (moved.Count == 0)
            {
                Assert.Equal(3, Directory.EnumerateFiles(folder, ".*.tmp").Count()); // All staged, none in place.
            }

            File.Move(from, to, overwrite: false);
            moved.Add(Path.GetFileName(to));
        }

        var result = PlanReplyFiles.Write(folder, [("A1-r31.json", "{}"), ("comment-1-0000000a.json", "{}"), ("comment-1-0000000b.json", "{}")], Move);

        Assert.Equal(ReplyFilesOutcome.Written, result.Outcome);
        Assert.Equal(["comment-1-0000000a.json", "comment-1-0000000b.json", "A1-r31.json"], moved);
        Assert.Empty(Directory.EnumerateFiles(folder, ".*.tmp"));
    }

    [Fact]
    public void A_name_already_taken_is_never_overwritten_and_the_send_is_undone() // APB10, APB18
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "A1-r31.json"), "{\"first\":true}");

        var moved = new List<string>();
        var result = PlanReplyFiles.Write(folder, [("comment-1-0000000a.json", "{}"), ("A1-r31.json", "{\"second\":true}")], (from, to) =>
        {
            File.Move(from, to, overwrite: false);
            moved.Add(Path.GetFileName(to));
        });

        Assert.Equal((ReplyFilesOutcome.AlreadyThere, (string?)"A1-r31.json"), result);
        Assert.Empty(moved); // Checked before any comment is moved in, so the planner never sees one (APB18).
        Assert.Equal(["A1-r31.json"], Entries);
        Assert.Equal("{\"first\":true}", File.ReadAllText(Path.Combine(folder, "A1-r31.json")));
    }
}
