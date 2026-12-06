using Switchboard.Api.Ui;

namespace Switchboard.Api.Tests.Ui;

/// <summary>ADR-0004 §6 and ADR-0006: the policy, with the exported inline scripts allowed by hash only.</summary>
public sealed class ContentSecurityPolicyTests : IDisposable
{
    private readonly UiFixture ui = new();

    public void Dispose() => ui.Dispose();

    [Fact]
    public void Without_inline_scripts_the_policy_is_exactly_the_one_in_adr_0004()
    {
        var policy = ContentSecurityPolicy.For([]);

        Assert.Equal(
            "default-src 'self'; connect-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; object-src 'none'; frame-ancestors 'none'",
            policy);
    }

    [Fact]
    public void Inline_scripts_of_every_exported_page_are_hashed_once_each_and_never_allowed_wholesale()
    {
        var hashes = InlineScriptHashes.Compute(ui.Root);

        Assert.Equal(
            new[] { UiFixture.HashOf(UiFixture.IndexScript), UiFixture.HashOf(UiFixture.IdScript), UiFixture.HashOf(UiFixture.NestedScript) }.Order(StringComparer.Ordinal),
            hashes);
        var policy = ContentSecurityPolicy.For(hashes);
        Assert.Contains($"script-src 'self' {string.Join(' ', hashes)};", policy, StringComparison.Ordinal);
        var scripts = policy.Split("; ").Single(directive => directive.StartsWith("script-src ", StringComparison.Ordinal));
        Assert.DoesNotContain("unsafe", scripts, StringComparison.Ordinal);
    }

    [Fact]
    public void Only_styles_may_be_inline_because_the_terminal_view_adds_its_own_style_elements()
    {
        var directives = ContentSecurityPolicy.For([UiFixture.HashOf(UiFixture.IndexScript)]).Split("; ");

        Assert.Equal(["style-src 'self' 'unsafe-inline'"], directives.Where(d => d.Contains("unsafe", StringComparison.Ordinal)));
        Assert.DoesNotContain(directives, d => d.StartsWith("script-src", StringComparison.Ordinal) && d.Contains("unsafe", StringComparison.Ordinal));
    }

    [Fact]
    public void A_missing_ui_folder_has_no_inline_scripts()
    {
        Assert.Empty(InlineScriptHashes.Compute(Path.Combine(ui.Root, "missing")));
    }
}
