using System.Net;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json.Nodes;
using Switchboard.Api.Tests.Plans;
using Switchboard.Api.Tests.Security;
using Switchboard.Api.Tests.Terminals;
using Switchboard.Application.Sessions;
using Switchboard.Application.Terminals;
using Switchboard.Domain.Sessions;

namespace Switchboard.Api.Tests.Factory;

/// <summary>
/// FR1 to FR11 (docs/rules/FR-factory-run.md): Simon starts one Claude Code Agent in Chief for a ready issue, in a
/// Switchboard-owned terminal in the repository's main checkout. <c>gh</c> is a fake script and the terminal host a
/// fake, so no test reaches GitHub or starts an agent.
/// </summary>
[UnsupportedOSPlatform("windows")]
public sealed class FactoryRunStartTests : IDisposable
{
    private const string Repo = "tinyrobotcompany/Switchboard";
    private const string Unreadable = "Switchboard could not read the request. Reload the page and try again.";
    private readonly PlanStateFolder state = new();
    private readonly FakeTerminalHost terminals = new();
    private readonly string bin;
    private readonly string log;
    private readonly SwitchboardFactory factory;
    private readonly TerminalsApp app;

    public FactoryRunStartTests()
    {
        bin = Path.Combine(state.Root, "bin");
        Directory.CreateDirectory(bin);
        log = Path.Combine(state.Root, "gh.log");
        factory = new SwitchboardFactory(state.Root);
        factory.Settings["Switchboard:GitHub:Executable"] = Path.Combine(bin, "gh");
        factory.Settings["Switchboard:GitHub:TimeoutMilliseconds"] = "1500";
        FakeGh(loggedIn: true);
        app = new TerminalsApp(factory, terminals);
        // A started terminal is listed from then on, as tmux lists it.
        terminals.AfterStart = start =>
        {
            lock (terminals.Listed) terminals.Listed.Add(Terminal(start.Id!));
            return null;
        };
    }

    public void Dispose()
    {
        app.Dispose();
        factory.Dispose();
        state.Dispose();
    }

    // #12 is ready, #13 has a draft pull request, #165 is an epic.
    private const string Issues = """
        [{"number":12,"title":"Ready one","labels":[{"name":"P1"}],"body":"## Acceptance criteria\n- [ ] ok\n","url":"https://github.com/tinyrobotcompany/Switchboard/issues/12"},
         {"number":13,"title":"Taken","labels":[],"body":"## Acceptance criteria\n- [ ] ok\n","url":"https://github.com/tinyrobotcompany/Switchboard/issues/13"},
         {"number":14,"title":"Also ready","labels":[],"body":"## Acceptance criteria\n- [ ] ok\n","url":"https://github.com/tinyrobotcompany/Switchboard/issues/14"},
         {"number":15,"title":"Ready too","labels":[],"body":"## Acceptance criteria\n- [ ] ok\n","url":"https://github.com/tinyrobotcompany/Switchboard/issues/15"}]
        """;

    private const string PullRequests = """
        [{"number":230,"isDraft":true,"closingIssuesReferences":[{"number":13,"repository":{"name":"Switchboard","owner":{"login":"tinyrobotcompany"}}}],"url":"https://github.com/tinyrobotcompany/Switchboard/pull/230"}]
        """;

    private void FakeGh(bool loggedIn)
    {
        File.WriteAllText(Path.Combine(bin, "issues.json"), Issues);
        File.WriteAllText(Path.Combine(bin, "prs.json"), PullRequests);
        var behave = loggedIn ? "" : "echo 'To get started with GitHub CLI, please run:  gh auth login' >&2; exit 4";
        var script = $$"""
            #!/bin/sh
            printf '%s\n' "$*" >> '{{log}}'
            {{behave}}
            if [ "$1" = issue ]; then cat '{{bin}}/issues.json'; else cat '{{bin}}/prs.json'; fi
            """;
        var path = Path.Combine(bin, "gh");
        File.WriteAllText(path, script.Replace("\r", "", StringComparison.Ordinal));
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    private string[] Calls() => File.Exists(log) ? File.ReadAllLines(log) : [];

    private static OwnedTerminal Terminal(string id) =>
        new(id, AgentKind.ClaudeCode, "/somewhere", new DateTimeOffset(2026, 12, 23, 9, 0, 0, TimeSpan.Zero));

    private string Runs => Path.Combine(state.Root, "factory", "runs");

    private string[] RunFiles() => Directory.Exists(Runs) ? [.. Directory.EnumerateFileSystemEntries(Runs).Select(Path.GetFileName).Order(StringComparer.Ordinal)!] : [];

    private string GitFolder(string name, string origin)
    {
        var folder = Path.Combine(state.Root, "repos", name);
        Directory.CreateDirectory(Path.Combine(folder, ".git"));
        File.WriteAllText(Path.Combine(folder, ".git", "HEAD"), "ref: refs/heads/main\n");
        File.WriteAllText(Path.Combine(folder, ".git", "config"), $"[core]\n\tbare = false\n[remote \"origin\"]\n\turl = {origin}\n");
        return folder;
    }

    private string Worktree(string main, string name)
    {
        var worktreeGit = Path.Combine(main, ".git", "worktrees", name);
        Directory.CreateDirectory(worktreeGit);
        File.WriteAllText(Path.Combine(worktreeGit, "HEAD"), "ref: refs/heads/x\n");
        File.WriteAllText(Path.Combine(worktreeGit, "commondir"), "../..\n");
        var worktree = Path.Combine(state.Root, "repos", name);
        Directory.CreateDirectory(worktree);
        File.WriteAllText(Path.Combine(worktree, ".git"), $"gitdir: {worktreeGit}\n");
        return worktree;
    }

    private void PlanIn(string id, string folder)
    {
        state.AddFixture("good/plant-care-s3", id);
        var plan = state.ReadPlan(id);
        plan["id"] = id;
        plan["repository"]!["path"] = folder;
        state.WritePlan(id, plan);
    }

    private void AgentIn(string id, string folder)
    {
        _ = app.Server;
        app.Sessions.Receive(new SessionEvent(id, null, DateTimeOffset.UtcNow, "{}", new SessionStarted(AgentKind.ClaudeCode, folder, "main", folder)));
    }

    /// <summary>The repository's main checkout, known through a plan.</summary>
    private string KnownSwitchboard()
    {
        var folder = GitFolder("switchboard", "https://github.com/tinyrobotcompany/Switchboard.git");
        PlanIn("coding-factory", folder);
        return folder;
    }

    private void Record(string terminal, string repository, int issue, bool listed)
    {
        Directory.CreateDirectory(Runs);
        File.WriteAllText(Path.Combine(Runs, terminal + ".json"),
            new JsonObject { ["schemaVersion"] = 1, ["repository"] = repository, ["issue"] = issue, ["terminal"] = terminal, ["startedAt"] = "2026-12-23T09:00:00.0000000+00:00" }.ToJsonString());
        if (listed) terminals.Listed.Add(Terminal(terminal));
    }

    private async Task<(HttpStatusCode Status, JsonNode? Body)> SendAsync(
        string body, string? origin = null, bool signedIn = true, CancellationToken cancellation = default, string path = "/api/factory/runs", HttpMethod? method = null)
    {
        using var client = app.CreateLocalClient();
        var request = new HttpRequestMessage(method ?? HttpMethod.Post, path) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        request.Headers.Add("Origin", origin ?? SwitchboardFactory.LocalOrigin);
        if (signedIn) SwitchboardFactory.WithCookie(request, await app.SignInAsync(client));
        using var response = await client.SendAsync(request, cancellation);
        var text = await response.Content.ReadAsStringAsync(CancellationToken.None);
        return (response.StatusCode, text.Length == 0 ? null : JsonNode.Parse(text));
    }

    private Task<(HttpStatusCode Status, JsonNode? Body)> StartAsync(int issue = 12, string repo = Repo, CancellationToken cancellation = default) =>
        SendAsync($$"""{"repo":"{{repo}}","issue":{{issue}}}""", cancellation: cancellation);

    private Task<(HttpStatusCode Status, JsonNode? Body)> BoardAsync() => SendAsync($$"""{"repo":"{{Repo}}"}""", path: "/api/factory/board");

    private void AssertNothingStarted()
    {
        Assert.Empty(terminals.Starts);
        Assert.Empty(RunFiles());
    }

    [Fact]
    public async Task A_ready_issue_starts_one_Claude_Code_Agent_in_Chief_with_the_fixed_first_message() // FR1 FR7 FR8
    {
        var folder = KnownSwitchboard();

        var (status, body) = await StartAsync();

        Assert.Equal(HttpStatusCode.Created, status);
        var start = Assert.Single(terminals.Starts);
        Assert.Equal(AgentKind.ClaudeCode, start.Agent);
        Assert.Equal(folder, start.ProjectDirectory);
        Assert.Null(start.Resume);
        Assert.True(Guid.TryParseExact(start.Id, "D", out _));
        Assert.Equal(
            "You are the Agent in Chief for issue #12 in tinyrobotcompany/Switchboard. Read it with `gh issue view 12 --repo tinyrobotcompany/Switchboard`, then this project's AGENTS.md and CLAUDE.md. Create your own branch and worktree first (branch-discipline). Clarify the issue with Simon before you plan, show him your workflow plan with every agent prompt, and wait for his approval of each launch. Never merge.",
            start.FirstMessage);
        Assert.Equal($$"""{"terminal":"{{start.Id}}"}""", body!.ToJsonString());
    }

    [Fact]
    public async Task The_run_record_is_private_and_written_before_the_terminal_starts() // FR8
    {
        KnownSwitchboard();
        string? seenBeforeStart = null;
        terminals.AfterStart = start =>
        {
            var file = Path.Combine(Runs, start.Id + ".json");
            seenBeforeStart = File.Exists(file) ? File.ReadAllText(file) : null;
            terminals.Listed.Add(Terminal(start.Id!));
            return null;
        };

        var (status, _) = await StartAsync();

        Assert.Equal(HttpStatusCode.Created, status);
        var id = terminals.Starts[0].Id!;
        Assert.NotNull(seenBeforeStart);
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(Runs));
        var file = Path.Combine(Runs, id + ".json");
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file));
        var record = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
        Assert.Equal(["schemaVersion", "repository", "issue", "terminal", "startedAt"], record.Select(pair => pair.Key));
        Assert.Equal(1, (int)record["schemaVersion"]!);
        Assert.Equal(Repo, (string)record["repository"]!);
        Assert.Equal(12, (int)record["issue"]!);
        Assert.Equal(id, (string)record["terminal"]!);
        Assert.True(DateTimeOffset.TryParse((string)record["startedAt"]!, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _));
    }

    [Theory]
    [InlineData("before")]
    [InlineData("after")]
    public async Task A_start_that_fails_says_so_and_leaves_no_record(string when) // FR8
    {
        KnownSwitchboard();
        if (when == "before") terminals.Failure = new TerminalHostException("tmux refused the command");
        else terminals.AfterStart = _ => new TerminalHostException("tmux refused the command");

        var (status, body) = await StartAsync();

        Assert.Equal(HttpStatusCode.InternalServerError, status);
        Assert.Equal("The Agent in Chief could not be started: tmux refused the command", (string)body!["message"]!);
        Assert.Empty(RunFiles());
        if (when == "after") Assert.Equal([terminals.Starts[0].Id!], terminals.Stops); // tmux may have started it
    }

    [Fact]
    public async Task A_late_failure_whose_terminal_is_still_listed_keeps_its_record_and_slot() // FR8 FR9
    {
        KnownSwitchboard();
        terminals.AfterStart = start =>
        {
            terminals.Listed.Add(Terminal(start.Id!)); // The agent started, then tmux failed, and stopping it did not end it.
            return new TerminalHostException("tmux refused the command");
        };

        var (status, _) = await StartAsync();
        terminals.AfterStart = null;
        var again = await StartAsync();

        Assert.Equal(HttpStatusCode.InternalServerError, status);
        var id = terminals.Starts[0].Id!;
        Assert.Contains(id, terminals.Stops);
        Assert.Equal(HttpStatusCode.Conflict, again.Status);
        Assert.Equal("#12 already has an Agent in Chief. Look in Sessions.", (string)again.Body!["message"]!);
        Assert.Equal([id + ".json"], RunFiles());
    }

    [Fact]
    public async Task A_worktree_s_run_starts_in_its_main_checkout() // FR4
    {
        var main = GitFolder("switchboard", "https://github.com/tinyrobotcompany/Switchboard.git");
        AgentIn("one", Worktree(main, "feature-wt"));

        var (status, _) = await StartAsync();

        Assert.Equal(HttpStatusCode.Created, status);
        Assert.Equal(main, Assert.Single(terminals.Starts).ProjectDirectory);
    }

    [Fact]
    public async Task With_several_folders_the_first_in_ordinal_order_is_used_whatever_the_letter_case() // FR4
    {
        var second = GitFolder("b-copy", "git@github.com:TinyRobotCompany/switchboard.git");
        var first = GitFolder("a-copy", "https://github.com/tinyrobotcompany/Switchboard");
        PlanIn("later", second);
        PlanIn("earlier", first);
        PlanIn("other", GitFolder("0-other", "https://github.com/o/other"));

        var (status, _) = await StartAsync(repo: "TINYROBOTCOMPANY/switchboard");

        Assert.Equal(HttpStatusCode.Created, status);
        Assert.Equal(first, Assert.Single(terminals.Starts).ProjectDirectory);
    }

    [Fact]
    public async Task With_no_known_folder_nothing_starts() // FR4
    {
        PlanIn("other", GitFolder("other", "https://github.com/o/other"));

        var (status, body) = await StartAsync();

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal("Switchboard knows no folder of tinyrobotcompany/Switchboard. Start a plan or an agent in it first.", (string)body!["message"]!);
        AssertNothingStarted();
    }

    public static TheoryData<string, string> BadBodies => new()
    {
        { "not json", Unreadable },
        { "[]", Unreadable },
        { "{}", Unreadable },
        { """{"repo":"tinyrobotcompany/Switchboard"}""", Unreadable },
        { """{"issue":12}""", Unreadable },
        { """{"repo":"--repo=evil/x","issue":12}""", "Name the repository as owner/name." },
        { """{"repo":"o/n --web","issue":12}""", "Name the repository as owner/name." },
        { """{"repo":"o/..","issue":12}""", "Name the repository as owner/name." },
        { """{"repo":42,"issue":12}""", "Name the repository as owner/name." },
        { """{"repo":"tinyrobotcompany/Switchboard","issue":"12"}""", "Name the issue by its number." },
        { """{"repo":"tinyrobotcompany/Switchboard","issue":0}""", "Name the issue by its number." },
        { """{"repo":"tinyrobotcompany/Switchboard","issue":-1}""", "Name the issue by its number." },
        { """{"repo":"tinyrobotcompany/Switchboard","issue":1.5}""", "Name the issue by its number." },
        { """{"repo":"tinyrobotcompany/Switchboard","issue":1000000000}""", "Name the issue by its number." },
        { """{"repo":"tinyrobotcompany/Switchboard","issue":true}""", "Name the issue by its number." },
        { """{"repo":"tinyrobotcompany/Switchboard","issue":12,"pad":"{pad}"}""", Unreadable },
    };

    [Theory]
    [MemberData(nameof(BadBodies))]
    public async Task A_bad_request_is_refused_before_anything_is_read_written_or_started(string body, string message) // FR1 FR2
    {
        KnownSwitchboard();

        var (status, answer) = await SendAsync(body.Replace("{pad}", new string('x', 4 * 1024), StringComparison.Ordinal));

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal(message, (string)answer!["message"]!);
        Assert.Empty(Calls());
        AssertNothingStarted();
    }

    [Fact]
    public async Task The_largest_body_still_read_is_4_KiB() // FR1
    {
        KnownSwitchboard();
        var start = """{"repo":"tinyrobotcompany/Switchboard","issue":12,"pad":""";
        var body = start + "\"" + new string('x', 4 * 1024 - start.Length - 3) + "\"}"; // {...,"pad":"xx…x"}
        Assert.Equal(4 * 1024, Encoding.UTF8.GetByteCount(body));

        var (status, _) = await SendAsync(body);

        Assert.Equal(HttpStatusCode.Created, status);
    }

    [Theory]
    [InlineData("crossSite")]
    [InlineData("noOrigin")]
    [InlineData("signedOut")]
    [InlineData("get")]
    [InlineData("put")]
    public async Task A_request_that_fails_the_local_checks_starts_nothing(string kind) // FR1
    {
        KnownSwitchboard();
        var body = $$"""{"repo":"{{Repo}}","issue":12}""";

        var (status, _) = kind switch
        {
            "crossSite" => await SendAsync(body, origin: "https://evil.example"),
            "noOrigin" => await SendAsync(body, origin: "null"),
            "signedOut" => await SendAsync(body, signedIn: false),
            "get" => await SendAsync(body, method: HttpMethod.Get),
            _ => await SendAsync(body, method: HttpMethod.Put),
        };

        Assert.NotEqual(HttpStatusCode.Created, status);
        Assert.True((int)status >= 400, status.ToString());
        Assert.Empty(Calls());
        AssertNothingStarted();
    }

    [Fact]
    public async Task The_board_is_read_again_with_its_two_commands_before_a_start() // FR3
    {
        KnownSwitchboard();

        await StartAsync();

        Assert.Equal(
            [
                "issue list --repo tinyrobotcompany/Switchboard --state open --limit 200 --json number,title,labels,body,url",
                "pr list --repo tinyrobotcompany/Switchboard --state open --limit 200 --json number,isDraft,closingIssuesReferences,url",
            ],
            Calls().Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(13, HttpStatusCode.Conflict, "#13 is not ready: PR #230 is a draft.")]
    [InlineData(99, HttpStatusCode.Conflict, "#99 is not an open issue of tinyrobotcompany/Switchboard.")]
    public async Task An_issue_that_is_not_ready_now_starts_nothing(int issue, HttpStatusCode expected, string message) // FR3
    {
        KnownSwitchboard();

        var (status, body) = await StartAsync(issue);

        Assert.Equal(expected, status);
        Assert.Equal(message, (string)body!["message"]!);
        AssertNothingStarted();
    }

    [Theory]
    [InlineData("issues")]
    [InlineData("pullRequests")]
    public async Task A_board_cut_short_starts_nothing(string full) // FR3 FB17
    {
        KnownSwitchboard();
        var many = full == "issues"
            ? "[" + string.Join(",", Enumerable.Range(1, 200).Select(n => $$"""{"number":{{n}},"title":"Issue {{n}}","labels":[],"body":"## Acceptance criteria\n- [ ] ok\n","url":"https://github.com/tinyrobotcompany/Switchboard/issues/{{n}}"}""")) + "]"
            : "[" + string.Join(",", Enumerable.Range(1000, 200).Select(n => $$"""{"number":{{n}},"isDraft":false,"closingIssuesReferences":[],"url":"https://github.com/tinyrobotcompany/Switchboard/pull/{{n}}"}""")) + "]";
        File.WriteAllText(Path.Combine(bin, full == "issues" ? "issues.json" : "prs.json"), many);

        var (status, body) = await StartAsync();

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal("tinyrobotcompany/Switchboard has more than 200 open issues or pull requests, so Switchboard cannot tell whether #12 is ready.", (string)body!["message"]!);
        AssertNothingStarted();
    }

    [Fact]
    public async Task A_failed_read_of_GitHub_starts_nothing() // FR3
    {
        KnownSwitchboard();
        FakeGh(loggedIn: false);

        var (status, body) = await StartAsync();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
        Assert.Equal("Log in to GitHub first: run gh auth login in a terminal, then try again.", (string)body!["message"]!);
        AssertNothingStarted();
    }

    [Fact]
    public async Task A_third_run_is_refused_while_two_are_going() // FR5
    {
        KnownSwitchboard();
        Record("11111111-1111-4111-8111-111111111111", Repo, 14, listed: true);
        Record("22222222-2222-4222-8222-222222222222", "o/other", 3, listed: true);

        var (status, body) = await StartAsync();

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal("Two Agent in Chief runs are going. Start this one when one of them ends.", (string)body!["message"]!);
        Assert.Empty(terminals.Starts);
        Assert.Equal(2, RunFiles().Length);
    }

    [Fact]
    public async Task An_issue_with_a_going_run_gets_no_second_one() // FR5
    {
        KnownSwitchboard();
        Record("11111111-1111-4111-8111-111111111111", "TinyRobotCompany/switchboard", 12, listed: true);

        var (status, body) = await StartAsync();

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal("#12 already has an Agent in Chief. Look in Sessions.", (string)body!["message"]!);
        Assert.Empty(terminals.Starts);
    }

    [Fact]
    public async Task A_run_whose_terminal_is_gone_has_ended_and_frees_its_slot() // FR9
    {
        KnownSwitchboard();
        Record("11111111-1111-4111-8111-111111111111", Repo, 12, listed: false);
        Record("22222222-2222-4222-8222-222222222222", Repo, 14, listed: false);

        var (status, _) = await StartAsync();

        Assert.Equal(HttpStatusCode.Created, status);
        Assert.Equal([terminals.Starts[0].Id + ".json"], RunFiles());
    }

    [Fact]
    public async Task An_unreadable_record_still_takes_a_slot_while_its_terminal_is_listed() // FR9
    {
        KnownSwitchboard();
        Record("11111111-1111-4111-8111-111111111111", Repo, 14, listed: true);
        Directory.CreateDirectory(Runs);
        const string broken = "33333333-3333-4333-8333-333333333333";
        File.WriteAllText(Path.Combine(Runs, broken + ".json"), "{ not json");
        terminals.Listed.Add(Terminal(broken));

        var (status, body) = await StartAsync();

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal("Two Agent in Chief runs are going. Start this one when one of them ends.", (string)body!["message"]!);
    }

    [Fact]
    public async Task An_unreadable_record_whose_terminal_is_gone_is_removed() // FR9
    {
        KnownSwitchboard();
        Directory.CreateDirectory(Runs);
        File.WriteAllText(Path.Combine(Runs, "33333333-3333-4333-8333-333333333333.json"), "{ not json");

        var (status, _) = await StartAsync();

        Assert.Equal(HttpStatusCode.Created, status);
        Assert.Equal([terminals.Starts[0].Id + ".json"], RunFiles());
    }

    [Fact]
    public async Task Two_starts_at_once_for_one_issue_make_one_run() // FR6
    {
        KnownSwitchboard();
        terminals.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var first = StartAsync();
        var second = StartAsync();
        await Eventually(() => terminals.Starts.Count >= 1);
        await Task.Delay(300); // The other request waits its turn.
        terminals.Hold.SetResult();
        var answers = await Task.WhenAll(first, second);

        Assert.Single(terminals.Starts);
        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], answers.Select(answer => answer.Status).Order());
        Assert.Contains(answers, answer => (string?)answer.Body?["message"] == "#12 already has an Agent in Chief. Look in Sessions.");
    }

    [Fact]
    public async Task Three_starts_at_once_make_at_most_two_runs() // FR6 FR5
    {
        KnownSwitchboard();

        var answers = await Task.WhenAll(StartAsync(12), StartAsync(14), StartAsync(15));

        Assert.Equal(2, terminals.Starts.Count);
        Assert.Equal(2, answers.Count(answer => answer.Status == HttpStatusCode.Created));
        Assert.Equal(2, RunFiles().Length);
    }

    [Fact]
    public async Task A_start_the_page_gave_up_on_while_it_waited_its_turn_starts_nothing() // FR6
    {
        KnownSwitchboard();
        terminals.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = StartAsync(12);
        await Eventually(() => terminals.Starts.Count == 1);
        using var gaveUp = new CancellationTokenSource();
        var second = StartAsync(14, cancellation: gaveUp.Token);

        await Task.Delay(300); // The second request waits its turn.
        await gaveUp.CancelAsync();
        terminals.Hold.SetResult();
        Assert.Equal(HttpStatusCode.Created, (await first).Status);
        try
        {
            await second;
        }
        catch (OperationCanceledException)
        {
            // The page gave up, so it gets no answer.
        }

        await Task.Delay(200); // Time for a start that wrongly went on.
        Assert.Single(terminals.Starts);
        Assert.Single(RunFiles());
    }

    [Fact]
    public async Task The_board_is_read_once_the_request_has_its_turn() // FR6 FR3
    {
        KnownSwitchboard();
        terminals.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = StartAsync(12);
        await Eventually(() => terminals.Starts.Count == 1);
        var second = StartAsync(14);
        await Task.Delay(300); // The second request waits its turn.
        File.WriteAllText(Path.Combine(bin, "prs.json"), // Meanwhile a draft pull request for #14 is opened.
            """[{"number":240,"isDraft":true,"closingIssuesReferences":[{"number":14,"repository":{"name":"Switchboard","owner":{"login":"tinyrobotcompany"}}}],"url":"https://github.com/tinyrobotcompany/Switchboard/pull/240"}]""");
        terminals.Hold.SetResult();

        Assert.Equal(HttpStatusCode.Created, (await first).Status);
        var (status, body) = await second;
        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal("#14 is not ready: PR #240 is a draft.", (string)body!["message"]!);
        Assert.Single(terminals.Starts);
    }

    [Fact]
    public async Task Nothing_starts_on_its_own_when_a_run_ends_or_the_board_is_read() // FR10
    {
        KnownSwitchboard();
        Assert.Equal(HttpStatusCode.Created, (await StartAsync()).Status);
        terminals.Listed.Clear(); // The run ended.

        await BoardAsync();
        await BoardAsync();
        await Task.Delay(200);

        Assert.Single(terminals.Starts);
    }

    [Fact]
    public async Task The_board_names_the_issues_with_a_going_run_and_whether_it_can_start_one() // FR11
    {
        KnownSwitchboard();
        Record("33333333-3333-4333-8333-333333333333", Repo, 13, listed: true);
        Record("11111111-1111-4111-8111-111111111111", "TinyRobotCompany/Switchboard", 12, listed: true);
        Record("22222222-2222-4222-8222-222222222222", "o/other", 14, listed: true);
        Record("44444444-4444-4444-8444-444444444444", Repo, 15, listed: false);
        Record("0aaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa", Repo, 13, listed: true); // A second run for #13: the first terminal, ordinal

        var (status, body) = await BoardAsync();

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("""[{"issue":12,"terminal":"11111111-1111-4111-8111-111111111111"},{"issue":13,"terminal":"0aaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa"}]""",
            body!["runs"]!.ToJsonString());
        Assert.True((bool)body["canStart"]!);
        Assert.Equal(2, Calls().Length); // Only the two FB20 reads.
        Assert.Empty(terminals.Starts);
        Assert.Equal(["0aaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa.json", "11111111-1111-4111-8111-111111111111.json", "22222222-2222-4222-8222-222222222222.json",
            "33333333-3333-4333-8333-333333333333.json"], RunFiles()); // FR9
    }

    [Fact]
    public async Task A_board_with_no_known_folder_cannot_start_a_run() // FR11
    {
        var (status, body) = await BoardAsync();

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("[]", body!["runs"]!.ToJsonString());
        Assert.False((bool)body["canStart"]!);
    }

    [Fact]
    public async Task A_failed_terminal_listing_still_shows_the_board_with_no_runs() // FR11
    {
        KnownSwitchboard();
        Record("11111111-1111-4111-8111-111111111111", Repo, 12, listed: true);
        terminals.ListFailure = new TerminalHostException("tmux did not answer");

        var (status, body) = await BoardAsync();

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("[]", body!["runs"]!.ToJsonString());
        Assert.Single(RunFiles()); // Not known to have ended, so kept.
    }

    [Fact]
    public async Task A_failed_terminal_listing_starts_nothing() // FR8 FR9
    {
        KnownSwitchboard();
        terminals.ListFailure = new TerminalHostException("tmux did not answer");

        var (status, body) = await StartAsync();

        Assert.Equal(HttpStatusCode.InternalServerError, status);
        Assert.Equal("The Agent in Chief could not be started: tmux did not answer", (string)body!["message"]!);
        AssertNothingStarted();
    }

    [Fact]
    public async Task An_unreadable_runs_folder_still_shows_the_board_and_a_start_fails_in_words() // FR11 FR8
    {
        KnownSwitchboard();
        Record("11111111-1111-4111-8111-111111111111", Repo, 12, listed: true);
        File.SetUnixFileMode(Runs, UnixFileMode.None);
        try
        {
            var (boardStatus, board) = await BoardAsync();
            var (startStatus, start) = await StartAsync(14);

            Assert.Equal(HttpStatusCode.OK, boardStatus);
            Assert.Equal("[]", board!["runs"]!.ToJsonString());
            Assert.Equal(HttpStatusCode.InternalServerError, startStatus);
            Assert.StartsWith("The Agent in Chief could not be started: ", (string)start!["message"]!, StringComparison.Ordinal);
            Assert.Empty(terminals.Starts);
        }
        finally
        {
            File.SetUnixFileMode(Runs, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public async Task Removing_many_ended_records_never_hides_a_going_one() // FR9 FR5
    {
        KnownSwitchboard();
        for (var n = 0; n < 200; n++) Record(Guid.NewGuid().ToString("D"), Repo, 15, listed: false);
        Record("ffffffff-ffff-4fff-8fff-fffffffffffe", Repo, 13, listed: true);
        Record("ffffffff-ffff-4fff-8fff-ffffffffffff", "o/other", 3, listed: true);

        var (status, body) = await StartAsync();

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal("Two Agent in Chief runs are going. Start this one when one of them ends.", (string)body!["message"]!);
        Assert.Equal(2, RunFiles().Length);
    }

    [Fact]
    public async Task A_board_read_never_removes_the_record_of_a_start_that_finished_while_it_listed() // FR9 FR6
    {
        KnownSwitchboard();
        var slowListing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        terminals.ListAsAsked = true;
        terminals.ListHold = slowListing;
        var board = BoardAsync();
        await terminals.ListWaiting.Task.WaitAsync(TimeSpan.FromSeconds(30)); // The board read is listing, slowly.
        terminals.ListHold = null; // Only that listing is slow.
        var start = StartAsync();
        await Task.Delay(300); // A start that does not wait for the board read finishes now.
        slowListing.SetResult();

        Assert.Equal(HttpStatusCode.OK, (await board).Status);
        Assert.Equal(HttpStatusCode.Created, (await start).Status);
        Assert.Equal([terminals.Starts[0].Id + ".json"], RunFiles());
    }

    [Fact]
    public async Task An_existing_runs_folder_is_made_private() // FR8
    {
        KnownSwitchboard();
        Directory.CreateDirectory(Runs);
        File.SetUnixFileMode(Path.GetDirectoryName(Runs)!, (UnixFileMode)0b111_101_101);
        File.SetUnixFileMode(Runs, (UnixFileMode)0b111_101_101);

        Assert.Equal(HttpStatusCode.Created, (await StartAsync()).Status);

        var ownerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        Assert.Equal(ownerOnly, File.GetUnixFileMode(Path.GetDirectoryName(Runs)!));
        Assert.Equal(ownerOnly, File.GetUnixFileMode(Runs));
    }

    private static async Task Eventually(Func<bool> condition)
    {
        for (var tries = 0; tries < 150 && !condition(); tries++)
        {
            await Task.Delay(20);
        }

        Assert.True(condition());
    }
}
