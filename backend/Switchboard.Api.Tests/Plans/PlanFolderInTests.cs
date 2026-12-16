using Switchboard.Api.Plans;

namespace Switchboard.Api.Tests.Plans;

/// <summary>A plan folder path is resolved and stays inside its parent, whatever the name (CodeQL cs/path-injection on #201).</summary>
public sealed class PlanFolderInTests
{
    [Theory]
    [InlineData("plant-care", true)]
    [InlineData("..", false)]
    [InlineData("../other", false)]
    [InlineData("a/../../x", false)]
    [InlineData(".", false)]
    [InlineData("", false)]
    public void A_plan_folder_is_always_inside_its_parent(string name, bool allowed)
    {
        var parent = Path.Combine(Path.GetTempPath(), "sb-plans");

        if (allowed)
        {
            Assert.Equal(Path.Combine(Path.GetFullPath(parent), name), PlanLocks.FolderIn(parent, name));
        }
        else
        {
            Assert.Throws<ArgumentException>(() => PlanLocks.FolderIn(parent, name));
        }
    }
}
