using Switchboard.Application.Updates;

namespace Switchboard.Application.Tests.Updates;

public sealed class ReleaseVersionTests
{
    [Theory]
    [InlineData("0.23.1", 0, 23, 1)]
    [InlineData("v1.2.3", 1, 2, 3)]
    [InlineData(" 10.0.42\n", 10, 0, 42)]
    public void A_release_version_or_tag_is_read(string text, int major, int minor, int patch)
    {
        Assert.True(ReleaseVersion.TryParse(text, out var version));
        Assert.Equal(new ReleaseVersion(major, minor, patch), version);
        Assert.Equal($"{major}.{minor}.{patch}", version!.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1.2")]
    [InlineData("1.2.3-rc.1")] // Homebrew installs only full releases, so a pre-release is never offered.
    [InlineData("1.2.3.4")]
    [InlineData("v1.2.x")]
    [InlineData("99999999999.0.0")]
    public void Anything_else_is_not_one(string? text) => Assert.False(ReleaseVersion.TryParse(text, out _));

    [Fact]
    public void Versions_compare_by_number_not_by_text()
    {
        Assert.True(new ReleaseVersion(0, 10, 0).CompareTo(new ReleaseVersion(0, 9, 9)) > 0);
        Assert.True(new ReleaseVersion(1, 0, 0).CompareTo(new ReleaseVersion(0, 99, 99)) > 0);
        Assert.True(new ReleaseVersion(0, 23, 2).CompareTo(new ReleaseVersion(0, 23, 10)) < 0);
        Assert.Equal(0, new ReleaseVersion(0, 23, 1).CompareTo(new ReleaseVersion(0, 23, 1)));
    }
}
