using Switchboard.Domain.Plans;

namespace Switchboard.Domain.Tests.Plans;

/// <summary>Only <c>&lt;state&gt;/plans/&lt;id&gt;/plan.json</c> with a valid id is read (plan-state.schema.json, planId).</summary>
public sealed class PlanIdTests
{
    [Theory]
    [InlineData("plant-care")]
    [InlineData("switchboard-plan")]
    [InlineData("a")]
    [InlineData("0-plan")]
    public void A_lower_case_name_of_letters_digits_and_dashes_is_a_plan_id(string id)
    {
        Assert.True(PlanId.IsValid(id));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("_workflows")]
    [InlineData("..")]
    [InlineData(".")]
    [InlineData("../etc")]
    [InlineData("plant/care")]
    [InlineData("plant\\care")]
    [InlineData("Plant-care")]
    [InlineData("-plan")]
    [InlineData(".hidden")]
    [InlineData("plan\n")]
    [InlineData("plan care")]
    [InlineData("plän")]
    public void Anything_else_is_not(string? id)
    {
        Assert.False(PlanId.IsValid(id));
    }

    [Fact]
    public void A_plan_id_has_at_most_64_characters()
    {
        Assert.True(PlanId.IsValid(new string('a', 64)));
        Assert.False(PlanId.IsValid(new string('a', 65)));
    }
}
