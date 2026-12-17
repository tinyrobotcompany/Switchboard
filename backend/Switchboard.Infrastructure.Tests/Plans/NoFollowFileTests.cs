using System.Diagnostics;
using System.Runtime.Versioning;
using Switchboard.Infrastructure.Plans;

namespace Switchboard.Infrastructure.Tests.Plans;

/// <summary>
/// APB2, APB19: a plan output is opened once, never through a link and never blocking, and only a plain file is read,
/// through the one handle opened, whatever is put at its path afterwards (Simon, 2026-12-17: the native open).
/// </summary>
[UnsupportedOSPlatform("windows")]
public sealed class NoFollowFileTests : IDisposable
{
    private readonly PlanStateFolder state = new();

    private string PathOf(string name)
    {
        Directory.CreateDirectory(state.Plans);
        return Path.Combine(state.Plans, name);
    }

    public void Dispose() => state.Dispose();

    [Fact]
    public void A_plain_file_is_read_through_its_handle() // APB2
    {
        var path = PathOf("review.json");
        File.WriteAllText(path, "{\"a\":1}");

        var opened = NoFollowFile.Read(path, limit: 1024);

        Assert.Equal(NoFollowFile.Outcome.Read, opened.Outcome);
        Assert.Equal("{\"a\":1}"u8.ToArray(), opened.Bytes);
    }

    [Fact]
    public void A_link_is_never_followed_even_to_a_plain_file() // APB2
    {
        var target = PathOf("elsewhere.json");
        File.WriteAllText(target, "{\"a\":1}");
        var path = PathOf("review.json");
        File.CreateSymbolicLink(path, target);

        Assert.Equal(NoFollowFile.Outcome.NotPlain, NoFollowFile.Read(path, limit: 1024).Outcome);
    }

    [Fact]
    public async Task A_named_pipe_is_refused_at_once_never_waited_on() // APB2: opening a pipe for reading would block
    {
        var path = PathOf("review.json");
        using (var make = Process.Start(new ProcessStartInfo("mkfifo", [path]) { UseShellExecute = false })!)
        {
            await make.WaitForExitAsync();
            Assert.Equal(0, make.ExitCode);
        }

        var reading = Task.Run(() => NoFollowFile.Read(path, limit: 1024));
        var finished = await Task.WhenAny(reading, Task.Delay(TimeSpan.FromSeconds(5)));

        Assert.Same(reading, finished);
        Assert.Equal(NoFollowFile.Outcome.NotPlain, (await reading).Outcome);
    }

    [Fact]
    public void A_folder_is_refused() // APB2
    {
        var path = PathOf("review.json");
        Directory.CreateDirectory(path);

        Assert.Equal(NoFollowFile.Outcome.NotPlain, NoFollowFile.Read(path, limit: 1024).Outcome);
    }

    [Fact]
    public void A_missing_file_is_missing() // APB2
    {
        Assert.Equal(NoFollowFile.Outcome.Missing, NoFollowFile.Read(PathOf("review.json"), limit: 1024).Outcome);
    }

    [Fact]
    public void A_file_over_its_limit_is_read_no_further_than_one_byte_past_it() // APB16
    {
        var path = PathOf("review.json");
        File.WriteAllText(path, new string('a', 2000));

        var over = NoFollowFile.Read(path, limit: 1024);
        Assert.Equal((NoFollowFile.Outcome.TooLarge, (byte[]?)null), (over.Outcome, over.Bytes));
        File.WriteAllText(path, new string('a', 1024));
        Assert.Equal(NoFollowFile.Outcome.Read, NoFollowFile.Read(path, limit: 1024).Outcome);
    }

    [Fact]
    public void A_file_replaced_by_a_link_after_opening_is_still_read_through_the_handle_opened() // APB19
    {
        var path = PathOf("review.json");
        File.WriteAllText(path, "{\"first\":1}");
        var elsewhere = PathOf("elsewhere.json");
        File.WriteAllText(elsewhere, "{\"other\":1}");

        var opened = NoFollowFile.Read(path, limit: 1024, afterOpen: () =>
        {
            File.Delete(path);
            File.CreateSymbolicLink(path, elsewhere);
        });

        Assert.Equal("{\"first\":1}"u8.ToArray(), opened.Bytes);
    }
}
