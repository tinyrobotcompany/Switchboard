using Switchboard.Domain.Factory;

namespace Switchboard.Domain.Tests.Factory;

/// <summary>FB3 to FB6, FB17, FB23: what the board shows, in what order, built from GitHub's answer.</summary>
public sealed class FactoryBoardTests
{
    private const string Repo = "o/n";
    private const string Criteria = "## Acceptance criteria\n- [ ] ok\n";

    private static GitHubIssue Issue(int number, string body = Criteria, string? title = null, params string[] labels) =>
        new(number, title ?? $"Issue {number}", labels, body, $"https://github.com/o/n/issues/{number}");

    private static BoardView Build(GitHubIssue[] issues, GitHubPullRequest[]? prs = null, bool truncated = false) =>
        FactoryBoard.Build(Repo, issues, prs ?? [], truncated);

    [Fact]
    public void Issues_are_ordered_by_status_group_then_priority_then_number() // FB4
    {
        var board = Build([
            Issue(5, "## Outcome\nx\n"),                                  // not ready
            Issue(4, Criteria + "## Dependencies\n#3\n"),                 // blocked
            Issue(3, Criteria, labels: ["type:decision"]),                // needs decision
            Issue(2, Criteria),                                           // in progress
            Issue(9, Criteria),                                           // ready, no priority
            Issue(8, Criteria + "Priority: **P2** · Gate: **PL1**\n"),    // ready, P2 from the body
            Issue(7, Criteria, labels: ["P1"]),                           // ready, P1 from a label
            Issue(6, Criteria, labels: ["P0"]),                           // ready, P0
            Issue(1, Criteria, labels: ["P1"]),                           // ready, P1, lower number
        ], [new GitHubPullRequest(20, false, [2], "u")]);

        Assert.Equal([6, 1, 7, 8, 9, 2, 3, 4, 5], board.Items.Select(item => item.Number));
        Assert.Equal(["P0", "P1", "P1", "P2", null], board.Items.Take(5).Select(item => item.Priority));
    }

    [Fact]
    public void Each_status_is_counted() // FB3
    {
        var board = Build([Issue(1), Issue(2), Issue(3, "x"), Issue(4, Criteria, labels: ["type:decision"])]);

        Assert.Equal(new BoardCounts(Ready: 2, InProgress: 0, NeedsDecision: 1, Blocked: 0, NotReady: 1), board.Counts);
    }

    [Fact]
    public void Epics_are_not_work_items_but_name_the_issues_that_belong_to_them() // FB6
    {
        var board = Build([
            Issue(165, "x", "Plan: from idea to agent-ready plan", "epic", "P1"),
            Issue(171, "Parent issue: [SWB-083 #165](https://github.com/o/n/issues/165)\n" + Criteria),
            Issue(172, "Parent issue: #300\n" + Criteria),
        ]);

        Assert.DoesNotContain(board.Items, item => item.Number == 165);
        Assert.Equal(2, board.Counts.Ready);
        Assert.Equal(new BoardParent(165, "Plan: from idea to agent-ready plan"), board.Items.Single(item => item.Number == 171).Parent);
        Assert.Equal(new BoardParent(300, null), board.Items.Single(item => item.Number == 172).Parent);
    }

    [Fact]
    public void An_epic_still_counts_as_an_open_dependency() // FB6 FB13
    {
        var board = Build([Issue(165, "x", labels: "epic"), Issue(2, Criteria + "## Dependencies\n#165\n")]);

        Assert.Equal(IssueStatus.Blocked, Assert.Single(board.Items).Status);
    }

    [Fact]
    public void Each_item_carries_what_the_page_shows() // FB5
    {
        var item = Assert.Single(Build([Issue(7, Criteria, "Do the thing", "P1")]).Items);

        Assert.Equal(new BoardItem(7, "Do the thing", "P1", IssueStatus.Ready, "Ready for an agent", "https://github.com/o/n/issues/7", null), item);
    }

    [Fact]
    public void A_truncated_list_is_said() // FB17
    {
        Assert.True(Build([Issue(1)], truncated: true).Truncated);
        Assert.False(Build([Issue(1)]).Truncated);
    }

    [Fact]
    public void Secret_looking_text_in_titles_is_hidden() // FB23
    {
        var board = Build([
            Issue(1, Criteria, "Leaked ghp_abcdefghijklmnopqrstuvwxyz0123456789 here"),
            Issue(2, Criteria, "Parent is epic", "x"),
            Issue(3, "Parent issue: #4\n" + Criteria),
            Issue(4, "x", "Epic with sk-proj-ABCDEFGHIJKLMNOPQRSTUV1234", "epic"),
        ]);

        Assert.Equal("Leaked [hidden] here", board.Items.Single(item => item.Number == 1).Title);
        Assert.Equal("Epic with [hidden]", board.Items.Single(item => item.Number == 3).Parent!.Title);
    }

    [Fact]
    public void Only_github_links_of_the_repository_are_kept() // FB5
    {
        var hostile = new GitHubIssue(1, "x", [], Criteria, "javascript:alert(1)");
        var otherHost = new GitHubIssue(2, "x", [], Criteria, "https://evil.example/o/n/issues/2");

        var board = Build([hostile, otherHost]);

        Assert.All(board.Items, item => Assert.Equal($"https://github.com/o/n/issues/{item.Number}", item.Url));
    }
}
