using System.Diagnostics;
using System.Net;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json.Nodes;
using Switchboard.Api.Tests.Plans;
using Microsoft.Extensions.DependencyInjection;
using Switchboard.Api.Tests.Security;
using Switchboard.Application.Sessions;
using Switchboard.Domain.Sessions;

namespace Switchboard.Api.Tests.Factory;

/// <summary>
/// FB18 to FB25, FB2, FB26: the board is read through exactly two fixed <c>gh</c> commands, only from a checked POST,
/// and every failure is a plain sentence. <c>gh</c> is a fake script here, which records how it was started; no test
/// reaches GitHub.
/// </summary>
[UnsupportedOSPlatform("windows")]
public sealed class FactoryBoardEndpointTests : IDisposable
{
    private const string Repo = "tinyrobotcompany/Switchboard";
    private readonly PlanStateFolder state = new();
    private readonly string bin;
    private readonly string log;
    private readonly SwitchboardFactory factory;

    public FactoryBoardEndpointTests()
    {
        bin = Path.Combine(state.Root, "bin");
        Directory.CreateDirectory(bin);
        log = Path.Combine(state.Root, "gh.log");
        factory = new SwitchboardFactory(state.Root);
        factory.Settings["Switchboard:GitHub:Executable"] = Path.Combine(bin, "gh");
        factory.Settings["Switchboard:GitHub:TimeoutMilliseconds"] = "1500";
        FakeGh(Answers.Normal);
    }

    public void Dispose()
    {
        factory.Dispose();
        state.Dispose();
    }

    private static readonly System.Text.Json.JsonSerializerOptions Plain = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private enum Answers { Normal, NotLoggedIn, NotFound, Hangs, Huge, NotJson, PrFails, LoudFailure, Full, FullPullRequests }

    private const string Issues = """
        [{"number":12,"title":"Ready one ghp_abcdefghijklmnopqrstuvwxyz0123456789","labels":[{"name":"P1"}],"body":"## Acceptance criteria\n- [ ] ok\n","url":"https://github.com/tinyrobotcompany/Switchboard/issues/12"},
         {"number":13,"title":"Taken","labels":[],"body":"## Acceptance criteria\n- [ ] ok\n","url":"https://github.com/tinyrobotcompany/Switchboard/issues/13"},
         {"number":165,"title":"An epic","labels":[{"name":"epic"}],"body":"x","url":"https://github.com/tinyrobotcompany/Switchboard/issues/165"}]
        """;

    /// <summary>The fixture plus #14, which depends on PR #31: not among the first 200 open PRs of a full list.</summary>
    private static readonly string IssuesWithAPullRequestDependency = Issues.TrimEnd()[..^1].TrimEnd() +
        """,{"number":14,"title":"Waits","labels":[],"body":"## Acceptance criteria\n- [ ] ok\n## Dependencies\n- PR #31\n","url":"https://github.com/tinyrobotcompany/Switchboard/issues/14"}]""";

    private const string PullRequests = """
        [{"number":230,"isDraft":true,"closingIssuesReferences":[{"number":13,"repository":{"name":"switchboard","owner":{"login":"TinyRobotCompany"}}}],"url":"https://github.com/tinyrobotcompany/Switchboard/pull/230"},
         {"number":231,"isDraft":false,"closingIssuesReferences":[{"number":12,"repository":{"name":"Tempo","owner":{"login":"tinyrobotcompany"}}}],"url":"https://github.com/tinyrobotcompany/Switchboard/pull/231"}]
        """;

    /// <summary>A fake gh that logs its folder, arguments and environment, then answers as asked.</summary>
    private void FakeGh(Answers answers)
    {
        File.WriteAllText(Path.Combine(bin, "issues.json"), answers switch
        {
            Answers.Full => Many(200),
            Answers.FullPullRequests => IssuesWithAPullRequestDependency,
            _ => Issues,
        });
        var child = Path.Combine(bin, "gh-child-sleep");
        // A child with its own name, which keeps running until it is ended: the check needs the whole tree ended.
        File.WriteAllText(child, "#!/bin/sh\nwhile :; do sleep 1; done\n");
        File.SetUnixFileMode(child, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        File.WriteAllText(Path.Combine(bin, "prs.json"), answers == Answers.FullPullRequests ? ManyPullRequests(200) : PullRequests);
        var behave = answers switch
        {
            Answers.NotLoggedIn => "echo 'To get started with GitHub CLI, please run:  gh auth login' >&2; exit 4",
            Answers.NotFound => "echo 'GraphQL: Could not resolve to a Repository with the name' >&2; exit 1",
            Answers.Hangs => $"'{bin}/gh-child-sleep' 30",
            Answers.Huge => "head -c 1100000 /dev/zero | tr '\\0' 'a'; exit 0",
            Answers.NotJson => "echo 'not json'; exit 0",
            Answers.PrFails => "if [ \"$1\" = pr ]; then echo boom >&2; exit 1; fi",
            Answers.LoudFailure => "head -c 300000 /dev/zero | tr '\\0' 'e' >&2; exit 1", // far more than 64 KiB of errors
            _ => "",
        };
        var script = $$"""
            #!/bin/sh
            printf '%s|%s|%s|%s|%s|%s|%s|%s|%s|%s|%s|%s|%s|%s|%s|%s|%s|%s|%s|%s|%s|%s\n' "$PWD" "$*" "${GH_PROMPT_DISABLED-unset}" "${GH_NO_UPDATE_NOTIFIER-unset}" "${GH_PAGER-unset}" "${NO_COLOR-unset}" "${GH_HOST-unset}" "${GH_TOKEN-unset}" "${GITHUB_TOKEN-unset}" "${GH_ENTERPRISE_TOKEN-unset}" "${GITHUB_ENTERPRISE_TOKEN-unset}" "${GH_REPO-unset}" "${GIT_DIR-unset}" "${GIT_CEILING_DIRECTORIES-unset}" "${GH_CONFIG_DIR-unset}" "${HTTPS_PROXY-unset}" "${GH_DEBUG-unset}" "${SWITCHBOARD_TEST_OTHER-unset}" "${HOME:+set}" "${DBUS_SESSION_BUS_ADDRESS-unset}" "${XDG_RUNTIME_DIR-unset}" "${XDG_CONFIG_HOME-unset}" >> '{{log}}'
            {{behave}}
            if [ "$1" = issue ]; then cat '{{bin}}/issues.json'; else cat '{{bin}}/prs.json'; fi
            """;
        var path = Path.Combine(bin, "gh");
        File.WriteAllText(path, script.Replace("\r", "", StringComparison.Ordinal));
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    private static string Many(int count) =>
        "[" + string.Join(",", Enumerable.Range(1, count).Select(n =>
            $$"""{"number":{{n}},"title":"Issue {{n}}","labels":[],"body":"## Acceptance criteria\n- [ ] ok\n","url":"https://github.com/o/n/issues/{{n}}"}""")) + "]";

    private static string ManyPullRequests(int count) =>
        "[" + string.Join(",", Enumerable.Range(1000, count).Select(n =>
            $$"""{"number":{{n}},"isDraft":false,"closingIssuesReferences":[],"url":"https://github.com/o/n/pull/{{n}}"}""")) + "]";

    private string[] Calls() => File.Exists(log) ? File.ReadAllLines(log) : [];

    private async Task<(HttpStatusCode Status, JsonNode? Body)> ReadBoardAsync(string body = $$"""{"repo":"{{Repo}}"}""", string? origin = null, bool signedIn = true)
    {
        using var client = factory.CreateLocalClient();
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/factory/board") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        request.Headers.Add("Origin", origin ?? SwitchboardFactory.LocalOrigin);
        if (signedIn) SwitchboardFactory.WithCookie(request, await factory.SignInAsync(client));
        using var response = await client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, text.Length == 0 ? null : JsonNode.Parse(text));
    }

    [Fact]
    public async Task Gh_gets_only_the_allowed_environment_and_never_finds_a_git_checkout() // FB31
    {
        string[] names = ["GH_HOST", "GH_TOKEN", "GITHUB_TOKEN", "GH_ENTERPRISE_TOKEN", "GITHUB_ENTERPRISE_TOKEN", "GH_REPO",
            "GH_CONFIG_DIR", "HTTPS_PROXY", "GH_DEBUG", "SWITCHBOARD_TEST_OTHER",
            "DBUS_SESSION_BUS_ADDRESS", "XDG_RUNTIME_DIR", "XDG_CONFIG_HOME"];
        var before = names.ToDictionary(name => name, Environment.GetEnvironmentVariable);
        try
        {
            foreach (var name in names) Environment.SetEnvironmentVariable(name, "from-the-shell");
            var (status, _) = await ReadBoardAsync();

            Assert.Equal(HttpStatusCode.OK, status);
            var calls = Calls().Select(line => line.Split('|')).ToArray();
            Assert.Equal(2, calls.Length);
            Assert.All(calls, call =>
            {
                Assert.Equal(["unset", "unset", "unset", "unset", "unset", "unset"], call[6..12]);
                Assert.Equal(Path.Combine(Path.GetFullPath(state.Root), ".no-git"), call[12]); // git finds no repository
                Assert.Equal(Path.GetDirectoryName(Path.GetFullPath(state.Root).TrimEnd(Path.DirectorySeparatorChar)), call[13]);
                Assert.Equal(["unset", "unset", "unset", "unset"], call[14..18]); // an allow-list: nothing else from the shell
                Assert.Equal("set", call[18]); // HOME still reaches gh, so it finds Simon's own login
                // On Linux gh keeps its token in the system keyring and its config under XDG_CONFIG_HOME: those still reach it.
                Assert.Equal(["from-the-shell", "from-the-shell", "from-the-shell"], call[19..22]);
            });
        }
        finally
        {
            foreach (var (name, value) in before) Environment.SetEnvironmentVariable(name, value);
        }
    }

    [Fact]
    public async Task The_board_is_built_from_two_fixed_read_commands() // FB20 FB18
    {
        var (status, body) = await ReadBoardAsync();

        Assert.Equal(HttpStatusCode.OK, status);
        var calls = Calls().Select(line => line.Split('|')).ToArray();
        Assert.Equal(2, calls.Length);
        Assert.Equal(
            [
                "issue list --repo tinyrobotcompany/Switchboard --state open --limit 200 --json number,title,labels,body,url",
                "pr list --repo tinyrobotcompany/Switchboard --state open --limit 200 --json number,isDraft,closingIssuesReferences,url",
            ],
            calls.Select(call => call[1]).Order(StringComparer.Ordinal));
        Assert.All(calls, call =>
        {
            Assert.Equal(Path.GetFullPath(state.Root), Path.GetFullPath(call[0])); // the state folder, never a repository
            Assert.Equal(["1", "1", "", "1"], call[2..6]);
        });
        Assert.Equal(Repo, (string)body!["repository"]!);
        Assert.False((bool)body["truncated"]!);
        Assert.True(DateTimeOffset.TryParse((string)body["readAt"]!, out _));
    }

    [Fact]
    public async Task The_answer_carries_each_item_its_counts_and_hidden_secrets() // FB3 FB5 FB11 FB23
    {
        var (_, body) = await ReadBoardAsync();

        var items = body!["items"]!.AsArray();
        Assert.Equal(
            """{"number":12,"title":"Ready one [hidden]","priority":"P1","status":"ready","reason":"Ready for an agent","url":"https://github.com/tinyrobotcompany/Switchboard/issues/12","parent":null}""",
            items[0]!.ToJsonString());
        Assert.Equal("PR #230 is a draft", (string)items[1]!["reason"]!);
        Assert.Equal("inProgress", (string)items[1]!["status"]!);
        Assert.Equal(2, items.Count);
        Assert.Equal("""{"ready":1,"inProgress":1,"needsDecision":0,"blocked":0,"notReady":0}""", body["counts"]!.ToJsonString());
    }

    [Fact]
    public async Task A_pull_request_closing_an_issue_of_another_repository_leaves_ours_alone() // FB11
    {
        var (_, body) = await ReadBoardAsync();

        // PR #231 closes tinyrobotcompany/Tempo#12, not this repository's #12; PR #230 closes ours, whatever the case.
        var items = body!["items"]!.AsArray();
        Assert.Equal("ready", (string)items.Single(item => (int)item!["number"]! == 12)!["status"]!);
        Assert.Equal("inProgress", (string)items.Single(item => (int)item!["number"]! == 13)!["status"]!);
    }

    [Theory]
    [InlineData(nameof(Answers.Full))]
    [InlineData(nameof(Answers.FullPullRequests))]
    public async Task A_full_page_of_issues_or_pull_requests_says_it_is_truncated(string answers) // FB17
    {
        FakeGh(Enum.Parse<Answers>(answers));

        var (_, body) = await ReadBoardAsync();

        Assert.True((bool)body!["truncated"]!);
    }

    [Fact]
    public async Task A_dependency_missing_from_a_full_pull_request_list_is_unknown_not_closed() // FB17
    {
        FakeGh(Answers.FullPullRequests);

        var (_, body) = await ReadBoardAsync();

        var waits = body!["items"]!.AsArray().Single(item => (int)item!["number"]! == 14)!;
        Assert.Equal("blocked", (string)waits["status"]!);
        Assert.Equal("Depends on #31, which is not in the first 200 open issues or pull requests; check it on GitHub", (string)waits["reason"]!);
    }

    public static TheoryData<string> BadBodies => new()
    {
        """{"repo":"--repo=evil/x"}""",
        """{"repo":"o/n --web"}""",
        """{"repo":"o/.."}""",
        """{"repo":""}""",
        """{"repo":42}""",
        """{}""",
        "not json",
    };

    [Theory]
    [MemberData(nameof(BadBodies))]
    public async Task A_bad_repository_is_refused_before_any_process_starts(string body) // FB19
    {
        var (status, answer) = await ReadBoardAsync(body);

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("Name the repository as owner/name.", (string)answer!["message"]!);
        Assert.Empty(Calls());
    }

    [Theory]
    [InlineData("crossSite")]
    [InlineData("noOrigin")]
    [InlineData("signedOut")]
    public async Task A_request_that_fails_the_local_checks_starts_no_process(string kind) // FB18
    {
        var (status, _) = kind switch
        {
            "crossSite" => await ReadBoardAsync(origin: "https://evil.example"),
            "noOrigin" => await ReadBoardAsync(origin: "null"),
            _ => await ReadBoardAsync(signedIn: false),
        };

        Assert.True(status is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized, status.ToString());
        Assert.Empty(Calls());
    }

    [Fact]
    public async Task Reading_the_board_with_get_is_not_allowed() // FB18
    {
        using var client = factory.CreateLocalClient();
        var request = SwitchboardFactory.WithCookie(new HttpRequestMessage(HttpMethod.Get, "/api/factory/board?repo=o/n"), await factory.SignInAsync(client));
        using var response = await client.SendAsync(request);

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(Calls());
    }

    public static TheoryData<string, string> Failures => new()
    {
        { "missing", "Switchboard needs the GitHub CLI (gh). Install it, then try again." },
        { nameof(Answers.NotLoggedIn), "Log in to GitHub first: run gh auth login in a terminal, then try again." },
        { nameof(Answers.NotFound), "GitHub found no repository tinyrobotcompany/Switchboard that you can read." },
        { nameof(Answers.Hangs), "GitHub did not answer in time. Try again." },
        { nameof(Answers.Huge), "GitHub's answer could not be read. Try again." },
        { nameof(Answers.NotJson), "GitHub's answer could not be read. Try again." },
        { nameof(Answers.PrFails), "GitHub's answer could not be read. Try again." },
        // A failure with a lot of error output is still that failure, never a timeout: the error output keeps draining.
        { nameof(Answers.LoudFailure), "GitHub's answer could not be read. Try again." },
    };

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task Each_failure_is_a_plain_sentence(string kind, string message) // FB21 FB24 TT3
    {
        Fail(kind);

        var (status, body) = await ReadBoardAsync();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
        Assert.Equal(message, (string)body!["message"]!);
        Assert.DoesNotContain("Exception", body.ToJsonString(), StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Failures))]
    [Trait("Category", "Performance")] // TT1: CI only.
    public async Task Each_failure_answers_within_ten_seconds(string kind, string _) // FB21 FB24: a hanging gh is ended at the timeout
    {
        Fail(kind);
        var timer = Stopwatch.StartNew();

        await ReadBoardAsync();

        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(10), $"took {timer.Elapsed}");
    }

    private void Fail(string kind)
    {
        if (kind == "missing") factory.Settings["Switchboard:GitHub:Executable"] = Path.Combine(bin, "no-such-gh");
        else FakeGh(Enum.Parse<Answers>(kind));
    }

    [Fact]
    public async Task A_hanging_gh_is_ended_at_the_timeout() // FB21 FB24
    {
        FakeGh(Answers.Hangs);

        await ReadBoardAsync();

        foreach (var name in new[] { Path.Combine(bin, "gh"), "gh-child-sleep" })
        {
            using var check = Process.Start(new ProcessStartInfo("pgrep", ["-f", name]) { RedirectStandardOutput = true })!;
            await check.WaitForExitAsync();
            Assert.Equal("", (await check.StandardOutput.ReadToEndAsync()).Trim()); // the script and its child both ended
        }
    }

    [Fact]
    public async Task Two_reads_at_once_each_run_their_own_commands() // FB24
    {
        var reads = await Task.WhenAll(ReadBoardAsync(), ReadBoardAsync());

        Assert.All(reads, read => Assert.Equal(HttpStatusCode.OK, read.Status));
        Assert.Equal(4, Calls().Length);
    }

    [Fact]
    public async Task Turned_off_it_says_so_and_starts_nothing() // FB22
    {
        factory.Settings["Switchboard:GitHub:Enabled"] = "false";

        var (status, body) = await ReadBoardAsync();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
        Assert.Equal("Reading GitHub is turned off in Switchboard's settings.", (string)body!["message"]!);
        Assert.Empty(Calls());
    }

    // FB2, FB26: the repositories Switchboard knows come from its plans' folders, read from Git's files, with no process.

    private string GitFolder(string name, string? origin)
    {
        var folder = Path.Combine(state.Root, "repos", name);
        Directory.CreateDirectory(Path.Combine(folder, ".git"));
        File.WriteAllText(Path.Combine(folder, ".git", "HEAD"), "ref: refs/heads/main\n");
        File.WriteAllText(Path.Combine(folder, ".git", "config"),
            origin is null ? "[core]\n\tbare = false\n" : $"[core]\n\tbare = false\n[remote \"origin\"]\n\turl = {origin}\n");
        return folder;
    }

    private void PlanIn(string id, string folder, bool archived = false)
    {
        state.AddFixture("good/plant-care-s3", id);
        var plan = state.ReadPlan(id);
        plan["id"] = id;
        plan["repository"]!["path"] = folder;
        state.WritePlan(id, plan);
        if (archived)
        {
            var archive = Path.Combine(state.Root, "archive", "plans");
            Directory.CreateDirectory(archive);
            Directory.Move(Path.Combine(state.Plans, id), Path.Combine(archive, id));
        }
    }

    private async Task<JsonArray> RepositoriesAsync()
    {
        using var client = factory.CreateLocalClient();
        var request = SwitchboardFactory.WithCookie(new HttpRequestMessage(HttpMethod.Get, "/api/factory/repositories"), await factory.SignInAsync(client));
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync())!["repositories"]!.AsArray();
    }

    [Fact]
    public async Task The_plans_repositories_are_listed_from_their_git_remotes_without_any_process() // FB2 FB26
    {
        PlanIn("voxa", GitFolder("voxa", "git@github.com:simonholmes001/voxa.git"));
        PlanIn("tempo", GitFolder("tempo", "https://github.com/tinyrobotcompany/Tempo"));
        PlanIn("local", GitFolder("local", origin: null));
        PlanIn("lab", GitFolder("lab", "https://gitlab.com/o/n.git"));
        PlanIn("old", GitFolder("old", "https://github.com/o/old"), archived: true);

        var list = await RepositoriesAsync();

        Assert.Equal(
            """[{"repository":"simonholmes001/voxa","uses":"plan voxa"},{"repository":"tinyrobotcompany/Tempo","uses":"plan tempo"}]""",
            list.ToJsonString(Plain));
        Assert.Empty(Calls());
    }

    private void Agent(string id, string workingDirectory, string? repository)
    {
        var sessions = factory.Services.GetRequiredService<SessionCatalog>();
        sessions.Receive(new SessionEvent(id, null, DateTimeOffset.UtcNow, "{}", new SessionStarted(AgentKind.ClaudeCode, workingDirectory, "main", repository)));
    }

    [Fact]
    public async Task Agent_sessions_add_their_repositories_and_come_first() // FB2 FB26
    {
        var switchboard = GitFolder("switchboard", "https://github.com/tinyrobotcompany/Switchboard.git");
        var plain = GitFolder("plain", "git@github.com:o/plain.git");
        PlanIn("coding-factory", switchboard);
        PlanIn("zz", GitFolder("zz", "https://github.com/o/aaa"));
        _ = factory.Server;
        Agent("one", Path.Combine(switchboard, "backend"), repository: switchboard); // its repository
        Agent("two", switchboard, repository: switchboard);
        Agent("three", plain, repository: null); // no repository: its working folder

        var list = await RepositoriesAsync();

        Assert.Equal(
            """[{"repository":"o/plain","uses":"1 agent"},{"repository":"tinyrobotcompany/Switchboard","uses":"2 agents · plan coding-factory"},{"repository":"o/aaa","uses":"plan zz"}]""",
            list.ToJsonString(Plain));
        Assert.Empty(Calls());
    }

    [Fact]
    public async Task A_worktree_uses_its_main_repository_config() // FB26
    {
        var main = GitFolder("main", "https://github.com/o/main");
        var worktreeGit = Path.Combine(main, ".git", "worktrees", "wt");
        Directory.CreateDirectory(worktreeGit);
        File.WriteAllText(Path.Combine(worktreeGit, "HEAD"), "ref: refs/heads/x\n");
        File.WriteAllText(Path.Combine(worktreeGit, "commondir"), "../..\n");
        var worktree = Path.Combine(state.Root, "repos", "wt");
        Directory.CreateDirectory(worktree);
        File.WriteAllText(Path.Combine(worktree, ".git"), $"gitdir: {worktreeGit}\n");
        PlanIn("wt", worktree);

        Assert.Equal("o/main", (string)Assert.Single(await RepositoriesAsync())!["repository"]!);
    }

    [Fact]
    public async Task An_oversized_config_is_not_read() // FB26
    {
        var folder = GitFolder("big", "https://github.com/o/big");
        File.AppendAllText(Path.Combine(folder, ".git", "config"), "#" + new string('x', 70 * 1024) + "\n");
        PlanIn("big", folder);

        Assert.Empty(await RepositoriesAsync());
    }
}
