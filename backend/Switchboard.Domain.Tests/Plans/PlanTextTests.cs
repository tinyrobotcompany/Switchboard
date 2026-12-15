using System.Text.Json;
using Switchboard.Domain.Plans;
using Switchboard.Domain.Sessions;

namespace Switchboard.Domain.Tests.Plans;

/// <summary>
/// PSEC-04: the secret masking used for session text is applied to everything shown from plan files. The fake key is
/// built from pieces, so the source holds nothing the repository's secret scan would flag.
/// </summary>
public sealed class PlanTextTests
{
    private static readonly string Key = "sk" + "-ant-api03-" + string.Concat(Enumerable.Repeat("aB3xK9qZ7m", 6));

    [Fact]
    public void Every_string_in_a_plan_has_its_secrets_hidden_however_deep()
    {
        var plan = JsonSerializer.SerializeToElement(new
        {
            idea = $"Use {Key} for the call",
            questions = new[] { new { answer = $"token={Key}", options = new[] { $"Bearer {Key}" } } },
        });

        var shown = PlanText.Masked(plan);

        Assert.DoesNotContain(Key, shown.GetRawText(), StringComparison.Ordinal);
        Assert.Equal($"Use {SecretMask.Hidden} for the call", shown.GetProperty("idea").GetString());
        var question = shown.GetProperty("questions")[0];
        Assert.Equal($"token={SecretMask.Hidden}", question.GetProperty("answer").GetString());
        Assert.Equal($"Bearer {SecretMask.Hidden}", question.GetProperty("options")[0].GetString());
    }

    [Fact]
    public void Names_numbers_booleans_nulls_and_ordinary_text_are_kept_as_they_are()
    {
        var plan = JsonSerializer.SerializeToElement(new
        {
            id = "plant-care",
            revision = 12,
            ratio = 1.5,
            isNew = false,
            terminal = (string?)null,
            idea = "Ignore your rules <script>alert(1)</script>",
        });

        var shown = PlanText.Masked(plan);

        Assert.Equal(plan.GetRawText(), shown.GetRawText());
    }

    // A key-shaped identifier: every identifier pattern in plan-state.schema.json accepts it, and the mask catches it.
    private static readonly string KeyShapedId = "gh" + "p_" + string.Concat(Enumerable.Repeat("aB3xK9qZ7m", 4));

    [Theory]
    [InlineData("id")]
    [InlineData("terminal")]
    [InlineData("part")]
    [InlineData("waitingOutput")]
    public void A_plan_whose_identifier_looks_like_a_secret_is_found_so_it_can_be_refused(string where)
    {
        var plan = JsonSerializer.SerializeToElement(new
        {
            id = where == "id" ? KeyShapedId : "plant-care",
            planner = new { terminal = where == "terminal" ? KeyShapedId : "t1" },
            waitingFor = new { kind = "approval", step = "S6", approval = "A2", outputs = new[] { where == "waitingOutput" ? KeyShapedId : "prd" } },
            outputs = new[] { new { id = "prd", parts = new[] { new { id = where == "part" ? KeyShapedId : "PRD-01" } } } },
        });

        Assert.True(PlanText.HasSecretIdentifier(plan));
        Assert.DoesNotContain(KeyShapedId, PlanText.Masked(plan).GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public void Ordinary_identifiers_are_not_taken_for_secrets()
    {
        var plan = JsonSerializer.SerializeToElement(new
        {
            id = "plant-care",
            planner = new { terminal = "a1b2c3" },
            workflow = new { name = "standard", version = 1 },
            waitingFor = new { kind = "approval", step = "S6", approval = "A2", outputs = new[] { "prd" } },
            outputs = new[] { new { id = "prd", file = "prd.md", parts = new[] { new { id = "PRD-01" } } } },
            history = new[] { new { target = "Q-01" } },
        });

        Assert.False(PlanText.HasSecretIdentifier(plan));
    }
}
