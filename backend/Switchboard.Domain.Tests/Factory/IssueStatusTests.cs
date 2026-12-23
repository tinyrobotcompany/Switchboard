using Switchboard.Domain.Factory;

namespace Switchboard.Domain.Tests.Factory;

/// <summary>FB11 to FB17: an issue's status and its reason in words, worked out from the issue alone (one source).</summary>
public sealed class IssueStatusTests
{
    private const string Repo = "tinyrobotcompany/Switchboard";
    private const string Ready = "Ready for an agent";
    private const string Criteria = "## Acceptance criteria\n- [ ] It works\n";

    private static GitHubIssue Issue(int number, string body = Criteria, params string[] labels) =>
        new(number, $"Issue {number}", labels, body, $"https://github.com/{Repo}/issues/{number}");

    private static IssueAssessment Of(GitHubIssue issue, int[]? open = null, GitHubPullRequest[]? prs = null, bool truncated = false) =>
        IssueStatuses.Of(issue, Repo, new HashSet<int>(open ?? []), prs ?? [], truncated);

    public static TheoryData<string, string, IssueStatus, string> Cases => new()
    {
        // FB11: an open PR that closes it; a draft says so.
        { "openPr", Criteria, IssueStatus.InProgress, "PR #230 is open" },
        { "draftPr", Criteria, IssueStatus.InProgress, "PR #230 is a draft" },
        // FB12
        { "decision", Criteria, IssueStatus.NeedsDecision, "A decision for you" },
        // FB13: open dependencies only, by number or same-repository URL; another repository is unknown.
        { "blocked", Criteria + "## Dependencies\n- Blocked by [SWB-086 #168](https://github.com/tinyrobotcompany/Switchboard/issues/168), #170, #9\n", IssueStatus.Blocked, "Blocked by #168, #170" },
        { "blockedByUrl", Criteria + "## Dependencies\nhttps://github.com/tinyrobotcompany/switchboard/issues/170\n", IssueStatus.Blocked, "Blocked by #170" },
        { "otherRepo", Criteria + "## Dependencies\n- Blocked by https://github.com/tinyrobotcompany/custom-skills/issues/60\n", IssueStatus.Blocked, "Depends on another repository; check it on GitHub" },
        { "closedDependency", Criteria + "## Dependencies\n- Blocked by #9\n", IssueStatus.Ready, "Ready for an agent" },
        { "noDependencies", Criteria + "## Dependencies\nNone.\n", IssueStatus.Ready, "Ready for an agent" },
        // A number outside the Dependencies section is not a dependency.
        { "numberElsewhere", "Parent issue: #165\n" + Criteria + "See #168.\n", IssueStatus.Ready, "Ready for an agent" },
        // FB13: GitHub's short form owner/name#N, same repository or another.
        { "shortSameRepo", Criteria + "## Dependencies\n- tinyrobotcompany/switchboard#170\n", IssueStatus.Blocked, "Blocked by #170" },
        { "shortOtherRepo", Criteria + "## Dependencies\n- tinyrobotcompany/Tempo#12\n", IssueStatus.Blocked, "Depends on another repository; check it on GitHub" },
        // FB13: a pull request named as a dependency blocks while it is open, and is never taken for an issue.
        { "openPrDependency", Criteria + "## Dependencies\n- needs PR #231 merged\n", IssueStatus.Blocked, "Blocked by PR #231" },
        { "pullUrlDependency", Criteria + "## Dependencies\n- https://github.com/tinyrobotcompany/Switchboard/pull/231\n", IssueStatus.Blocked, "Blocked by PR #231" },
        { "mergedPrDependency", Criteria + "## Dependencies\n- PR #500\n", IssueStatus.Ready, "Ready for an agent" },
        { "issueAndPr", Criteria + "## Dependencies\n- #170 and PR #231\n", IssueStatus.Blocked, "Blocked by #170, PR #231" },
        // FB16: a # line inside a fenced code block is not a heading.
        { "fencedSectionHeading", "```md\n## Dependencies\n#170\n```\n" + Criteria, IssueStatus.Ready, "Ready for an agent" },
        { "fencedThenReal", "~~~\n## Dependencies\nnone\n~~~\n" + Criteria + "## Dependencies\n#170\n", IssueStatus.Blocked, "Blocked by #170" },
        { "fencedCriteriaOnly", "```\n## Acceptance criteria\n- [ ] in an example\n```\n", IssueStatus.NotReady, "No acceptance criteria" },
        { "fencedComment", "## Acceptance criteria\n```sh\n# run this\n```\n- [ ] ok\n", IssueStatus.Ready, "Ready for an agent" },
        { "fencedTilde", "## Dependencies\n~~~\n# not a heading\n~~~\n#170\n" + Criteria, IssueStatus.Blocked, "Blocked by #170" },
        // FB14
        { "noCriteria", "## Outcome\nSomething.\n", IssueStatus.NotReady, "No acceptance criteria" },
        { "criteriaWithoutChecklist", "## Acceptance criteria\nIt works.\n", IssueStatus.NotReady, "No acceptance criteria" },
        { "checkedItem", "## Acceptance criteria\n- [x] Done already\n", IssueStatus.Ready, "Ready for an agent" },
        // A checklist under another heading does not count.
        { "checklistElsewhere", "## Tasks\n- [ ] Do it\n## Acceptance criteria\nSee above.\n", IssueStatus.NotReady, "No acceptance criteria" },
        // FB16: headings in any letter case, levels 2 to 4.
        { "headingCaseAndLevel", "#### ACCEPTANCE CRITERIA\n- [ ] ok\n### dependencies\n#170\n", IssueStatus.Blocked, "Blocked by #170" },
        { "levelOneHeading", "# Acceptance criteria\n- [ ] ok\n", IssueStatus.NotReady, "No acceptance criteria" },
        // FB15
        { "ready", Criteria, IssueStatus.Ready, "Ready for an agent" },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Each_issue_gets_one_status_and_its_reason_in_words(string kind, string body, IssueStatus status, string reason) // FB11 FB12 FB13 FB14 FB15 FB16
    {
        var labels = kind == "decision" ? new[] { "type:decision" } : [];
        var prs = kind switch
        {
            "openPr" => new[] { new GitHubPullRequest(230, false, [12], "https://github.com/x/y/pull/230") },
            "draftPr" => [new GitHubPullRequest(230, true, [12], "https://github.com/x/y/pull/230")],
            _ => [new GitHubPullRequest(231, false, [99], "https://github.com/x/y/pull/231")],
        };

        var assessment = Of(Issue(12, body, labels), open: [12, 168, 170, 165], prs: prs);

        Assert.Equal(new IssueAssessment(status, reason), assessment);
    }

    [Fact]
    public void The_first_rule_that_applies_wins() // FB16
    {
        var everything = "## Dependencies\n#168\n"; // blocked and without criteria
        var pr = new GitHubPullRequest(230, false, [12], "u");

        Assert.Equal(IssueStatus.InProgress, Of(Issue(12, everything, "type:decision"), [12, 168], [pr]).Status);
        Assert.Equal(IssueStatus.NeedsDecision, Of(Issue(12, everything, "type:decision"), [12, 168]).Status);
        Assert.Equal(IssueStatus.Blocked, Of(Issue(12, everything), [12, 168]).Status);
        Assert.Equal(IssueStatus.NotReady, Of(Issue(12, everything), [12]).Status);
    }

    [Fact]
    public void A_dependency_missing_from_a_truncated_list_is_unknown_never_closed() // FB17
    {
        var issue = Issue(12, Criteria + "## Dependencies\n#9\n");

        Assert.Equal(IssueStatus.Ready, Of(issue, [12]).Status);
        Assert.Equal(new IssueAssessment(IssueStatus.Blocked, "Depends on #9, which is not in the first 200 open issues or pull requests; check it on GitHub"),
            Of(issue, [12], truncated: true));
    }

    /// <summary>
    /// FB13, FB17 as one rule: GitHub numbers issues and pull requests from one sequence, so however a dependency is
    /// written, its number is open when it is an open issue or an open PR, named as a PR when it is one, closed when
    /// neither list holds it, and unknown (never closed) when either list was cut short.
    /// </summary>
    public static TheoryData<string, string> DependencyForms => new()
    {
        { "bare", "- #{0}" },
        { "short", "- tinyrobotcompany/switchboard#{0}" },
        { "issueUrl", "- https://github.com/tinyrobotcompany/Switchboard/issues/{0}" },
        { "prWord", "- PR #{0}" },
        { "pullUrl", "- https://github.com/tinyrobotcompany/Switchboard/pull/{0}" },
    };

    [Theory]
    [MemberData(nameof(DependencyForms))]
    public void Every_dependency_form_is_checked_against_open_issues_and_open_pull_requests(string form, string line) // FB13 FB17
    {
        IssueAssessment With(int number, bool truncated) => Of(
            Issue(12, Criteria + "## Dependencies\n" + string.Format(System.Globalization.CultureInfo.InvariantCulture, line, number) + "\n"),
            open: [12, 40], prs: [new GitHubPullRequest(41, false, [], $"https://github.com/{Repo}/pull/41")], truncated: truncated);

        Assert.True(new IssueAssessment(IssueStatus.Blocked, "Blocked by #40") == With(40, truncated: false), form + ": open issue");
        Assert.True(new IssueAssessment(IssueStatus.Blocked, "Blocked by PR #41") == With(41, truncated: false), form + ": open PR");
        Assert.True(new IssueAssessment(IssueStatus.Ready, Ready) == With(42, truncated: false), form + ": closed");
        Assert.True(new IssueAssessment(IssueStatus.Blocked,
            "Depends on #42, which is not in the first 200 open issues or pull requests; check it on GitHub") == With(42, truncated: true),
            form + ": a full list");
    }

    [Fact]
    public void An_issue_never_blocks_itself() // FB13
    {
        Assert.Equal(IssueStatus.Ready, Of(Issue(12, Criteria + "## Dependencies\nPart of #12\n"), [12]).Status);
    }
}
