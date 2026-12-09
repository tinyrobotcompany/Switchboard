using Switchboard.Api.Updates;
using Switchboard.Application.Updates;

namespace Switchboard.Api.Tests.Updates;

/// <summary>Simon (2026-12-09): the terminal that runs <c>switchboard</c> also says when a newer release exists.</summary>
public sealed class UpdateAnnouncementTests
{
    [Fact]
    public void A_newer_release_gives_one_line_with_the_upgrade_command()
    {
        var line = UpdateAnnouncement.For(new UpdateStatus("0.24.1", "0.25.0", Available: true));

        Assert.Equal("Switchboard 0.25.0 is available (you have 0.24.1): stop Switchboard with Ctrl+C and run switchboard to install it.", line);
    }

    [Theory]
    [InlineData("0.25.0", "0.25.0", false)]
    [InlineData(null, null, false)]
    public void Otherwise_it_says_nothing(string? current, string? latest, bool available) =>
        Assert.Null(UpdateAnnouncement.For(new UpdateStatus(current, latest, available)));
}
