using System.Text.RegularExpressions;
using Switchboard.Domain.Sessions;

namespace Switchboard.Domain.Tests.Sessions;

/// <summary>Issue #33 (PRD OBS-05): return-format reports read from what an agent writes, field by field.</summary>
public sealed class ReturnFormatTests
{
    private const string Full = """
        AGENT: tests
        Baseline SHA / worktree: c363b81 / /Users/example/demo/.worktrees/tests
        PR(s): #158
        Diff size vs main: 12,345 bytes
        Changes:
        - Added the parser
        - Kept every field word for word
        Tests and evidence: dotnet test, 140 passed
        Unresolved findings: none
        Cross-component requests: none
        Risks and readiness: ready for AiC review
        Questions for AiC: none
        """;

    private static IReadOnlyList<(string Name, string Value)> Fields(IReadOnlyList<ReportField> fields) =>
        [.. fields.Select(field => (field.Name, field.Value))];

    [Fact]
    public void A_full_report_is_read_field_by_field_word_for_word()
    {
        var report = Assert.Single(ReturnFormat.ReportsIn(Full));

        Assert.Equal(
            [
                ("AGENT", "tests"),
                ("Baseline SHA / worktree", "c363b81 / /Users/example/demo/.worktrees/tests"),
                ("PR(s)", "#158"),
                ("Diff size vs main", "12,345 bytes"),
                ("Changes", "- Added the parser\n- Kept every field word for word"),
                ("Tests and evidence", "dotnet test, 140 passed"),
                ("Unresolved findings", "none"),
                ("Cross-component requests", "none"),
                ("Risks and readiness", "ready for AiC review"),
                ("Questions for AiC", "none"),
            ],
            Fields(report));
        Assert.False(ReturnFormat.IsPartial(report));
    }

    [Fact]
    public void A_report_in_a_code_block_after_other_text_is_read_and_ends_with_the_block()
    {
        var text = $"Here is my report.\n\n```\n{Full}\n```\n\nThanks.";
        var report = Assert.Single(ReturnFormat.ReportsIn(text));
        Assert.Equal(("Questions for AiC", "none"), Fields(report)[^1]);
    }

    [Fact]
    public void Bold_field_names_are_read_as_well()
    {
        var text = "**AGENT:** docs\n**Changes:** README\n**Risks and readiness:** ready for AiC review";
        Assert.Equal(
            [("AGENT", "docs"), ("Changes", "README"), ("Risks and readiness", "ready for AiC review")],
            Fields(Assert.Single(ReturnFormat.ReportsIn(text))));
    }

    [Fact]
    public void A_report_missing_fields_is_flagged_partial_and_nothing_is_filled_in()
    {
        var report = Assert.Single(ReturnFormat.ReportsIn("AGENT: tests\nChanges: one\nTests and evidence: none run"));
        Assert.Equal(3, report.Count);
        Assert.True(ReturnFormat.IsPartial(report));
    }

    [Fact]
    public void Two_reports_in_one_message_are_both_read()
    {
        var reports = ReturnFormat.ReportsIn(Full + "\n\n" + Full.Replace("AGENT: tests", "AGENT: docs"));
        Assert.Equal(["tests", "docs"], reports.Select(report => report[0].Value));
    }

    [Theory]
    [InlineData("All done. Changes: none.")]
    [InlineData("AGENT: tests")] // A name alone is not a report.
    [InlineData("AGENT: <name>\nBaseline SHA / worktree: <sha> / <path>\nChanges: <bullets>")] // The format itself, quoted.
    [InlineData("")]
    public void Text_that_is_not_a_report_gives_none(string text)
    {
        Assert.Empty(ReturnFormat.ReportsIn(text));
    }

    [Fact]
    public void A_field_name_with_words_after_it_keeps_them_as_the_start_of_its_value()
    {
        var text = "AGENT: factory\nPR(s), merge order #61 then #59:\n- #61\n- #59\nTests and evidence (red then green): 12 passed";
        Assert.Equal(
            [("AGENT", "factory"), ("PR(s)", "merge order #61 then #59:\n- #61\n- #59"), ("Tests and evidence", "(red then green): 12 passed")],
            Fields(Assert.Single(ReturnFormat.ReportsIn(text))));
    }

    [Theory]
    [InlineData("Diff size: 12 kB", "12 kB")]
    [InlineData("Diff size vs base: 12 kB", "vs base: 12 kB")]
    [InlineData("Diff size vs each PR's own base: #59 12 kB", "vs each PR's own base: #59 12 kB")]
    public void A_diff_size_written_another_way_is_the_diff_size(string line, string value)
    {
        var report = Assert.Single(ReturnFormat.ReportsIn($"AGENT: tests\n{line}\nChanges: one"));
        Assert.Equal(("Diff size vs main", value), Fields(report)[1]);
    }

    [Fact]
    public void Changes_since_a_report_are_the_changes()
    {
        var report = Assert.Single(ReturnFormat.ReportsIn("AGENT: tests\nChanges since last report (#64): one\nRisks and readiness: ready"));
        Assert.Equal(("Changes", "since last report (#64): one"), Fields(report)[1]);
    }

    [Fact]
    public void A_line_in_a_field_that_starts_with_another_field_s_word_stays_in_its_field()
    {
        var text = "AGENT: docs\nChanges:\nChanges to the README were small.\nRisks and readiness: ready";
        Assert.Equal(("Changes", "Changes to the README were small."), Fields(Assert.Single(ReturnFormat.ReportsIn(text)))[1]);
    }

    [Fact]
    public void An_empty_field_is_kept_empty()
    {
        var report = Assert.Single(ReturnFormat.ReportsIn("AGENT: tests\nChanges:\nUnresolved findings: none"));
        Assert.Equal(("Changes", ""), Fields(report)[1]);
    }
}

/// <summary>Codex review of #158: a line too tangled to check in time loses nothing else.</summary>
public sealed class ReturnFormatTimeoutTests
{
    [Fact]
    public void A_line_that_times_out_is_plain_text_and_the_reports_around_it_are_kept()
    {
        const string text = "AGENT: one\nChanges: a\nTANGLED\nRisks and readiness: ready\n\nAGENT: two\nChanges: b\nRisks and readiness: ready";
        Match Tangled(string line) =>
            line == "TANGLED" ? throw new RegexMatchTimeoutException(line, "pattern", TimeSpan.FromMilliseconds(250)) : ReturnFormat.FieldOf(line);

        var reports = ReturnFormat.ReportsIn(text, Tangled);

        Assert.Equal(["one", "two"], reports.Select(report => report[0].Value));
        Assert.Equal("a\nTANGLED", reports[0][1].Value);
    }
}
