using System.Net;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Switchboard.Api.Factory;
using Switchboard.Api.Tests.Plans;
using Switchboard.Api.Tests.Security;
using Switchboard.Api.Tests.Terminals;
using Switchboard.Application.Plans;
using Switchboard.Application.Terminals;
using Switchboard.Domain.Sessions;

namespace Switchboard.Api.Tests.Factory;

/// <summary>The shared setup of the batch starter tests (BS1 to BS18): fake gh, fake terminal host and a manual clock.</summary>
[UnsupportedOSPlatform("windows")]
public abstract class BatchStarterTestBase : IDisposable
{
    private protected const string Repo = "tinyrobotcompany/Switchboard";
    private protected const string Name = "coding-factory-A6-r5";
    private protected const UnixFileMode OwnerOnlyFolder = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private protected const UnixFileMode OwnerOnlyFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private protected static readonly DateTimeOffset Start = new(2026, 12, 26, 9, 0, 0, TimeSpan.Zero);
    private protected readonly PlanStateFolder state = new();
    private protected readonly FakeTerminalHost terminals = new();
    private protected readonly ManualClock clock = new(Start);
    private protected readonly string bin;
    private protected readonly string log;
    private protected SwitchboardFactory factory;
    private protected TerminalsApp app;

    protected BatchStarterTestBase()
    {
        bin = Path.Combine(state.Root, "bin");
        Directory.CreateDirectory(bin);
        log = Path.Combine(state.Root, "gh.log");
        FakeGh(loggedIn: true);
        (factory, app) = NewApp(terminals);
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

    private protected (SwitchboardFactory, TerminalsApp) NewApp(FakeTerminalHost host, int every = 3_600_000, int first = 3_600_000)
    {
        var made = new SwitchboardFactory(state.Root);
        made.Settings["Switchboard:GitHub:Executable"] = Path.Combine(bin, "gh");
        made.Settings["Switchboard:GitHub:TimeoutMilliseconds"] = "3000";
        made.Settings["Switchboard:Factory:Batches:EveryMilliseconds"] = every.ToString(System.Globalization.CultureInfo.InvariantCulture);
        made.Settings["Switchboard:Factory:Batches:FirstMilliseconds"] = first.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return (made, new TerminalsApp(made, host, more: services => services.AddSingleton<TimeProvider>(clock)));
    }

    private protected void Restart(int every = 3_600_000, int first = 3_600_000)
    {
        app.Dispose();
        factory.Dispose();
        (factory, app) = NewApp(terminals, every, first);
    }

    // #12, #14 and #15 are ready, #13 has a draft pull request.
    private protected const string Issues = """
        [{"number":12,"title":"Ready one","labels":[{"name":"P1"}],"body":"## Acceptance criteria\n- [ ] ok\n","url":"https://github.com/tinyrobotcompany/Switchboard/issues/12"},
         {"number":13,"title":"Taken","labels":[],"body":"## Acceptance criteria\n- [ ] ok\n","url":"https://github.com/tinyrobotcompany/Switchboard/issues/13"},
         {"number":14,"title":"Also ready","labels":[],"body":"## Acceptance criteria\n- [ ] ok\n","url":"https://github.com/tinyrobotcompany/Switchboard/issues/14"},
         {"number":15,"title":"Ready too","labels":[],"body":"## Acceptance criteria\n- [ ] ok\n","url":"https://github.com/tinyrobotcompany/Switchboard/issues/15"}]
        """;

    private protected const string PullRequests = """
        [{"number":230,"isDraft":true,"closingIssuesReferences":[{"number":13,"repository":{"name":"Switchboard","owner":{"login":"tinyrobotcompany"}}}],"url":"https://github.com/tinyrobotcompany/Switchboard/pull/230"}]
        """;

    /// <summary>A fake gh: logged out it fails as gh does; a repository named Broken always fails; a delay makes it slow.</summary>
    private protected void FakeGh(bool loggedIn, string issues = Issues, double delay = 0)
    {
        File.WriteAllText(Path.Combine(bin, "issues.json"), issues);
        File.WriteAllText(Path.Combine(bin, "prs.json"), PullRequests);
        var loggedOut = "echo 'To get started with GitHub CLI, please run:  gh auth login' >&2; exit 4";
        var script = $$"""
            #!/bin/sh
            printf '%s\n' "$*" >> '{{log}}'
            {{(delay > 0 ? $"sleep {delay.ToString(System.Globalization.CultureInfo.InvariantCulture)}" : "")}}
            {{(loggedIn ? "" : loggedOut)}}
            case "$*" in *Broken*) {{loggedOut}};; esac
            if [ "$1" = issue ]; then cat '{{bin}}/issues.json'; else cat '{{bin}}/prs.json'; fi
            """;
        var path = Path.Combine(bin, "gh");
        File.WriteAllText(path, script.Replace("\r", "", StringComparison.Ordinal));
        File.SetUnixFileMode(path, OwnerOnlyFolder);
    }

    private protected const string LoggedOut = "Log in to GitHub first: run gh auth login in a terminal, then try again.";

    private protected string[] Calls() => File.Exists(log) ? File.ReadAllLines(log) : [];

    private protected static OwnedTerminal Terminal(string id) => new(id, AgentKind.ClaudeCode, "/somewhere", Start);

    private protected static string FirstMessage(int issue) =>
        $"You are the Agent in Chief for issue #{issue} in {Repo}. Read it with `gh issue view {issue} --repo {Repo}`, then this project's AGENTS.md and CLAUDE.md. "
        + "Create your own branch and worktree first (branch-discipline). Clarify the issue with Simon before you plan, show him your workflow plan with every agent prompt, "
        + "and wait for his approval of each launch. Never merge.";

    private protected string Runs => Path.Combine(state.Root, "factory", "runs");

    private protected string Batches => Path.Combine(state.Root, "factory", "batches");

    private protected string LockFile => Path.Combine(state.Root, "factory", "batches.lock");

    private protected string[] RunFiles() => Directory.Exists(Runs) ? [.. Directory.EnumerateFileSystemEntries(Runs).Select(Path.GetFileName).Order(StringComparer.Ordinal)!] : [];

    private protected string[] BatchFiles() => Directory.Exists(Batches) ? [.. Directory.EnumerateFileSystemEntries(Batches).Select(Path.GetFileName).Order(StringComparer.Ordinal)!] : [];

    private protected string GitFolder(string name, string origin)
    {
        var folder = Path.Combine(state.Root, "repos", name);
        Directory.CreateDirectory(Path.Combine(folder, ".git"));
        File.WriteAllText(Path.Combine(folder, ".git", "HEAD"), "ref: refs/heads/main\n");
        File.WriteAllText(Path.Combine(folder, ".git", "config"), $"[core]\n\tbare = false\n[remote \"origin\"]\n\turl = {origin}\n");
        return folder;
    }

    private protected void PlanIn(string id, string folder)
    {
        state.AddFixture("good/plant-care-s3", id);
        var plan = state.ReadPlan(id);
        plan["id"] = id;
        plan["repository"]!["path"] = folder;
        state.WritePlan(id, plan);
    }

    /// <summary>The repository's main checkout, known through the plan the batch belongs to.</summary>
    private protected string KnownSwitchboard(string plan = "coding-factory")
    {
        var folder = GitFolder("switchboard", "https://github.com/tinyrobotcompany/Switchboard.git");
        PlanIn(plan, folder);
        return folder;
    }

    private protected void RunRecord(string terminal, int issue, bool listed)
    {
        Directory.CreateDirectory(Runs);
        File.WriteAllText(Path.Combine(Runs, terminal + ".json"),
            new JsonObject { ["schemaVersion"] = 1, ["repository"] = Repo, ["issue"] = issue, ["terminal"] = terminal, ["startedAt"] = "2026-12-26T08:00:00.0000000+00:00" }.ToJsonString());
        if (listed) terminals.Listed.Add(Terminal(terminal));
    }

    private protected static JsonObject Entry(int issue, string state = "waiting", string? reason = null, string? terminal = null, DateTimeOffset? at = null) => new()
    {
        ["issue"] = issue,
        ["state"] = state,
        ["at"] = (at ?? Start.AddHours(-1)).ToString("O"),
        ["reason"] = reason,
        ["terminal"] = terminal,
    };

    private protected static JsonObject Record(IEnumerable<JsonObject> issues, string name = Name, string plan = "coding-factory", string repo = Repo,
        string approvedAt = "2026-12-26T08:00:00.0000000+00:00", JsonNode? paused = null) => new()
    {
        ["schemaVersion"] = 1,
        ["name"] = name,
        ["plan"] = plan,
        ["repository"] = repo,
        ["approvedAt"] = approvedAt,
        ["paused"] = paused,
        ["issues"] = new JsonArray([.. issues]),
    };

    /// <summary>Writes the record and, unless <paramref name="reply"/> is false, its approveBatch reply, without which it is not a batch (BS19).</summary>
    private protected string WriteBatch(JsonObject record, string? file = null, bool reply = true)
    {
        Directory.CreateDirectory(Batches);
        var path = Path.Combine(Batches, (file ?? (string)record["name"]!) + ".json");
        File.WriteAllText(path, record.ToJsonString());
        if (reply)
        {
            WriteReply(record);
        }

        return path;
    }

    /// <summary>The A6 reply that approved <paramref name="record"/>, in its plan's replies/ (BS19); nothing for a record it cannot name.</summary>
    private protected void WriteReply(JsonObject record, string folder = "replies", string kind = "approveBatch")
    {
        if (record["name"] is not JsonValue named || !named.TryGetValue<string>(out var name) || record["issues"] is not JsonArray entries)
        {
            return;
        }

        var at = name.LastIndexOf("-A6-r", StringComparison.Ordinal);
        if (at <= 0 || !long.TryParse(name[(at + 5)..], out var revision))
        {
            return;
        }

        var plan = name[..at];
        var issues = new JsonArray();
        foreach (var entry in entries)
        {
            if (entry is JsonObject { } item && item["issue"] is JsonValue number && number.TryGetValue<int>(out var issue)) issues.Add(issue);
        }

        var replies = Path.Combine(state.Root, "plans", plan, folder);
        Directory.CreateDirectory(replies);
        File.WriteAllText(Path.Combine(replies, $"A6-r{revision}.json"), new JsonObject
        {
            ["schemaVersion"] = 1, ["planId"] = plan, ["revision"] = revision, ["at"] = "2026-12-26T08:00:00Z", ["source"] = "tab",
            ["kind"] = kind, ["target"] = "A6", ["text"] = null, ["part"] = null, ["issues"] = issues,
        }.ToJsonString());
    }

    /// <summary>A batch of waiting issues, in this order.</summary>
    private protected string Batch(params int[] issues) => WriteBatch(Record(issues.Select(issue => Entry(issue))));

    private protected JsonObject ReadBatch(string name = Name) => JsonNode.Parse(File.ReadAllText(Path.Combine(Batches, name + ".json")))!.AsObject();

    private protected JsonObject IssueOf(int issue, string name = Name) =>
        ReadBatch(name)["issues"]!.AsArray().Select(entry => entry!.AsObject()).Single(entry => (int)entry["issue"]! == issue);

    private protected string StateOf(int issue, string name = Name) => (string)IssueOf(issue, name)["state"]!;

    /// <summary>A control: a good batch of another plan for #14, which a working starter starts beside what a test refuses.</summary>
    private protected void ControlBatch()
    {
        KnownSwitchboard("control-plan");
        WriteBatch(Record([Entry(14)], name: "control-plan-A6-r1", plan: "control-plan"));
    }

    private protected Task RoundAsync() => app.Get<BatchStarter>().RunRoundAsync(CancellationToken.None);

    private protected int[] StartedIssues() => [.. terminals.Starts.Select(start => Enumerable.Range(1, 99).Single(n => string.Equals(start.FirstMessage, FirstMessage(n), StringComparison.OrdinalIgnoreCase)))];

    private protected void AssertNothingStarted()
    {
        Assert.Empty(terminals.Starts);
        Assert.Empty(RunFiles());
    }

    private protected static async Task Eventually(Func<bool> condition, string what)
    {
        var until = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < until, $"Timed out waiting for {what}.");
            await Task.Delay(20);
        }
    }

    public static TheoryData<string, string> Unusable() => new()
    {
        { "over 64 KiB", Record([Entry(12)]).ToJsonString() + new string(' ', 64 * 1024) },
        { "not JSON", "{\"schemaVersion\":1," },
        { "an array", "[]" },
        { "schema 2", With(r => r["schemaVersion"] = 2) },
        { "another name", With(r => r["name"] = "coding-factory-A6-r6") },
        { "a bad plan id", With(r => r["plan"] = "Coding Factory") },
        { "a bad repository", With(r => r["repository"] = "not a name") },
        { "an option as repository", With(r => r["repository"] = "-x/y") },
        { "no issues", With(r => r["issues"] = new JsonArray()) },
        { "21 issues", With(r => r["issues"] = new JsonArray([.. Enumerable.Range(1, 21).Select(n => (JsonNode)Entry(n))])) },
        { "an issue twice", With(r => r["issues"] = new JsonArray(Entry(12), Entry(12))) },
        { "issue 0", With(r => r["issues"] = new JsonArray(Entry(0))) },
        { "issue 1000000000", With(r => r["issues"] = new JsonArray(Entry(1_000_000_000))) },
        { "an unknown state", With(r => r["issues"] = new JsonArray(Entry(12, state: "running"))) },
        { "a waiting issue with a reason", With(r => r["issues"] = new JsonArray(Entry(12, reason: "why"))) },
        { "a skipped issue without a reason", With(r => r["issues"] = new JsonArray(Entry(12, state: "skipped"), Entry(14))) },
        { "a started issue without a terminal", With(r => r["issues"] = new JsonArray(Entry(12, state: "started"), Entry(14))) },
        { "a terminal that is not an id", With(r => r["issues"] = new JsonArray(Entry(12, state: "started", terminal: "../x"), Entry(14))) },
        { "a waiting issue with a terminal", With(r => r["issues"] = new JsonArray(Entry(12, terminal: Guid.NewGuid().ToString("D")))) },
        { "a bad time", With(r => r["approvedAt"] = "yesterday") },
        { "a bad pause", With(r => r["paused"] = "yes") },
        { "a missing field", With(r => r.Remove("approvedAt")) },
        { "an extra field", With(r => r["extra"] = 1) },
        { "an entry with an extra field", With(r => r["issues"]![0]!["extra"] = 1) },
        { "a name of another plan", With(r => r["plan"] = "other-plan") },
        { "a removed issue with a terminal", With(r => r["issues"] = new JsonArray(Entry(12, "removed", reason: "out", terminal: Guid.NewGuid().ToString("D")), Entry(14))) },
        { "a skipped issue with a terminal", With(r => r["issues"] = new JsonArray(Entry(12, "skipped", reason: "out", terminal: Guid.NewGuid().ToString("D")), Entry(14))) },
        { "a starting issue without a terminal", With(r => r["issues"] = new JsonArray(Entry(12, "starting"), Entry(14))) },
        { "a failed issue without a reason", With(r => r["issues"] = new JsonArray(Entry(12, "failed"), Entry(14))) },
        { "an entry with a bad time", With(r => r["issues"]![0]!["at"] = "soon") },
        { "a pause without a reason", With(r => r["paused"] = new JsonObject { ["at"] = Start.ToString("O") }) },
        { "a pause with an extra field", With(r => r["paused"] = new JsonObject { ["at"] = Start.ToString("O"), ["reason"] = "x", ["by"] = "me" }) },
        { "a pause with a bad time", With(r => r["paused"] = new JsonObject { ["at"] = "now", ["reason"] = "x" }) },
    };

    private protected static string With(Action<JsonObject> change)
    {
        var record = Record([Entry(12)]);
        change(record);
        return record.ToJsonString();
    }

    private protected sealed class ManualClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
