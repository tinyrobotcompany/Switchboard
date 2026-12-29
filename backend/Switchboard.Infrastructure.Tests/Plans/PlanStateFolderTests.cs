namespace Switchboard.Infrastructure.Tests.Plans;

public sealed class PlanStateFolderTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Adding_a_second_plan_leaves_the_workflow_untouched(bool open) // CF2
    {
        using var state = new PlanStateFolder();
        state.AddFixture("good/plant-care-s3");
        var workflow = Path.Combine(state.Workflows, "standard-1.json");
        var original = File.ReadAllText(PlanStateFolder.Fixture("workflows/standard-1.json"));
        Assert.Equal(original, File.ReadAllText(workflow));

        File.AppendAllText(workflow, "\n");
        string second;
        using (open ? File.Open(workflow, FileMode.Open, FileAccess.Read, FileShare.None) : null)
        {
            second = state.AddFixture("good/switchboard-build");
        }

        Assert.True(File.Exists(state.PlanFile(second)));
        Assert.Equal(original + "\n", File.ReadAllText(workflow));
    }
}
