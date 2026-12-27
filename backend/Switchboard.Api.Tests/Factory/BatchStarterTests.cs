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

/// <summary>
/// BS1 to BS18 (docs/rules/BS-batch-starter.md, ADR-0018, #244): the batch starter starts the issues Simon approved at
/// A6, in his order, whenever fewer than 2 runs are going. <c>gh</c> is a fake script, the terminal host a fake and the
/// clock a manual one; the background rounds are set an hour apart, so each test runs its rounds itself.
/// </summary>
[UnsupportedOSPlatform("windows")]
public sealed class BatchStarterTests : BatchStarterTestBase
{
    // ---- The batch record -------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_waiting_issue_starts_one_Claude_Code_Agent_in_Chief_like_a_single_start() // BS1 BS9 BS16
    {
        var folder = KnownSwitchboard();
        Batch(12);

        await RoundAsync();

        var start = Assert.Single(terminals.Starts);
        Assert.Equal(AgentKind.ClaudeCode, start.Agent);
        Assert.Equal(folder, start.ProjectDirectory);
        Assert.Null(start.Resume);
        Assert.Equal(FirstMessage(12), start.FirstMessage);
        var entry = IssueOf(12);
        Assert.Equal("started", (string)entry["state"]!);
        Assert.Equal(start.Id, (string)entry["terminal"]!);
        Assert.Null(entry["reason"]);
        Assert.Equal(Start, DateTimeOffset.Parse((string)entry["at"]!, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal([start.Id + ".json"], RunFiles());
        Assert.Empty(terminals.Stops); // BS16: it types nothing and stops nothing.
        Assert.Empty(terminals.Lines);
    }

    [Fact]
    public async Task Nothing_in_a_plan_folder_starts_a_run() // BS1
    {
        KnownSwitchboard();
        var planFolder = Path.Combine(state.Plans, "coding-factory");
        var replies = Path.Combine(planFolder, "replies");
        Directory.CreateDirectory(Path.Combine(replies, "done"));
        var reply = """{"schemaVersion":1,"planId":"coding-factory","revision":5,"at":"2026-12-26T08:00:00Z","source":"tab","kind":"approveBatch","target":"A6","text":null,"part":null,"issues":[12]}""";
        File.WriteAllText(Path.Combine(replies, "A6-r5.json"), reply);
        File.WriteAllText(Path.Combine(replies, "done", "A6-r4.json"), reply);
        ControlBatch();
        File.WriteAllText(Path.Combine(planFolder, Name + ".json"), Record([Entry(12)]).ToJsonString());

        await RoundAsync();

        Assert.Equal([14], StartedIssues()); // Only the control, from Switchboard's own folder.
        Assert.Equal(["control-plan-A6-r1.json"], BatchFiles());
    }

    [Fact]
    public async Task The_record_is_private_and_written_whole_when_the_starter_changes_it() // BS1 BS4
    {
        KnownSwitchboard();
        var file = Batch(12);
        File.SetUnixFileMode(Batches, OwnerOnlyFolder | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        File.SetUnixFileMode(file, OwnerOnlyFile | UnixFileMode.GroupRead | UnixFileMode.OtherRead);

        await RoundAsync();

        Assert.Equal("started", StateOf(12));
        Assert.Equal(OwnerOnlyFolder, File.GetUnixFileMode(Batches));
        Assert.Equal(OwnerOnlyFile, File.GetUnixFileMode(file));
        Assert.Equal([Name + ".json"], BatchFiles()); // No temporary file is left behind.
    }

    /// <summary>BS2, BS3: records the starter must never use, each with what makes it unusable.</summary>
    [Fact]
    public async Task A_refused_record_is_reported_once_by_file_name() // BS3
    {
        KnownSwitchboard();
        Batch(12);
        File.WriteAllText(Path.Combine(Batches, "other-plan-A6-r2.json"), "{");

        await RoundAsync();
        await RoundAsync();

        Assert.Single(factory.Logs.Entries, entry => entry.Contains("other-plan-A6-r2.json", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("finished")]
    [InlineData("paused")]
    [InlineData("none")]
    public async Task A_round_with_nothing_to_start_reads_nothing_from_GitHub(string kind) // BS5 BS6
    {
        KnownSwitchboard();
        var file = kind switch
        {
            "finished" => WriteBatch(Record([Entry(12, "started", terminal: Guid.NewGuid().ToString("D")), Entry(13, "skipped", reason: "#13 is not ready: PR #230 is a draft."), Entry(14, "removed", reason: "Simon took it out.")])),
            "paused" => WriteBatch(Record([Entry(12)], paused: new JsonObject { ["at"] = Start.AddMinutes(-5).ToString("O"), ["reason"] = "Its Agent in Chief ended within a minute." })),
            _ => null,
        };
        var before = file is null ? null : File.ReadAllText(file);
        _ = app.Server;
        var listings = terminals.ListRequests;

        await RoundAsync();

        AssertNothingStarted();
        Assert.Empty(Calls());
        if (kind == "paused") Assert.True(terminals.ListRequests > listings); // An unfinished batch is settled, so it lists.
        else Assert.Equal(listings, terminals.ListRequests); // No unfinished batch: no tmux process at all.
        if (file is not null) Assert.Equal(before, File.ReadAllText(file)); // BS5: a finished record is kept as it is.

        // Control: a waiting issue makes the same starter read the board and start it.
        ControlBatch();
        await Eventually(() => app.Get<PlanCatalog>().Find("control-plan") is not null, "the control plan to be read");
        await RoundAsync();
        Assert.NotEmpty(Calls());
        Assert.Equal([14], StartedIssues());
    }

    // ---- When the starter acts --------------------------------------------------------------------------------------

    [Fact]
    public async Task With_two_runs_going_it_waits_and_starts_once_one_ends() // BS6
    {
        KnownSwitchboard();
        var first = Guid.NewGuid().ToString("D");
        RunRecord(first, 14, listed: true);
        RunRecord(Guid.NewGuid().ToString("D"), 15, listed: true);
        Batch(12);

        await RoundAsync();

        Assert.Empty(terminals.Starts);
        Assert.Empty(Calls());
        Assert.Equal("waiting", StateOf(12));

        lock (terminals.Listed) terminals.Listed.RemoveAll(t => t.Id == first); // The run for #14 ends.
        await RoundAsync();

        Assert.Equal([12], StartedIssues());
        Assert.Equal("started", StateOf(12));
    }

    [Fact]
    public async Task A_batch_approved_before_a_restart_starts_soon_after_Switchboard_starts() // BS6
    {
        KnownSwitchboard();
        Batch(12);

        Restart(first: 50);
        _ = app.Server;

        await Eventually(() => terminals.Starts.Count == 1, "the first round");
        Assert.Equal([12], StartedIssues());
    }

    [Fact]
    public async Task Rounds_run_again_and_again_in_the_background() // BS6
    {
        KnownSwitchboard();
        Restart(every: 100, first: 50);
        _ = app.Server;
        await Task.Delay(300);

        Batch(12);

        await Eventually(() => terminals.Starts.Count == 1, "a later round");
    }

    [Fact]
    public void A_round_runs_every_10_seconds_and_first_within_5_seconds_of_the_start() // BS6
    {
        var defaults = new BatchStarterOptions();

        Assert.Equal(10_000, defaults.EveryMilliseconds);
        Assert.InRange(defaults.FirstMilliseconds, 1, 5_000);
        Assert.Equal(3_600_000, app.Get<IOptions<BatchStarterOptions>>().Value.EveryMilliseconds); // Bound from the settings.
    }

    [Fact]
    public async Task The_oldest_batch_goes_first() // BS8
    {
        KnownSwitchboard();
        KnownSwitchboard("other-plan");
        WriteBatch(Record([Entry(14)], approvedAt: "2026-12-26T08:00:00.0000000+00:00"));
        WriteBatch(Record([Entry(12)], name: "other-plan-A6-r2", plan: "other-plan", approvedAt: "2026-12-26T07:00:00.0000000+00:00"));

        await RoundAsync();

        Assert.Equal([12, 14], StartedIssues());
    }

    [Fact]
    public async Task One_issue_per_batch_per_round_in_Simons_order() // BS8
    {
        KnownSwitchboard();
        Batch(14, 12);

        await RoundAsync();

        Assert.Equal([14], StartedIssues());
        Assert.Equal("waiting", StateOf(12));

        await RoundAsync();

        Assert.Equal([14, 12], StartedIssues());
    }

    [Fact]
    public async Task An_issue_never_starts_before_the_ones_ahead_of_it() // BS8
    {
        KnownSwitchboard();
        // #14 is ahead of #12 and still waiting while the board cannot be read; #12 must not overtake it.
        WriteBatch(Record([Entry(14), Entry(12)]));
        FakeGh(loggedIn: false);

        await RoundAsync();

        Assert.Empty(terminals.Starts);
        Assert.Equal("waiting", StateOf(14));
        Assert.Equal("waiting", StateOf(12));

        clock.Now = Start.AddSeconds(60);
        FakeGh(loggedIn: true);
        await RoundAsync();
        await RoundAsync();
        Assert.Equal([14, 12], StartedIssues()); // Control: once readable, they start in his order.
    }

    // ---- Starting an issue ------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("closed", 99, "#99 is not an open issue of tinyrobotcompany/Switchboard.")]
    [InlineData("not ready", 13, "#13 is not ready: PR #230 is a draft.")]
    [InlineData("has a run", 12, "#12 already has an Agent in Chief. Look in Sessions.")]
    [InlineData("no folder", 12, "Switchboard knows no folder of tinyrobotcompany/Switchboard. Start a plan or an agent in it first.")]
    public async Task An_issue_that_fails_a_check_is_skipped_and_the_next_one_starts(string what, int issue, string reason) // BS9 BS11
    {
        if (what == "no folder")
        {
            PlanIn("coding-factory", GitFolder("else", "https://github.com/someone/Else.git"));
        }
        else
        {
            KnownSwitchboard();
        }

        if (what == "has a run") RunRecord(Guid.NewGuid().ToString("D"), 12, listed: true);
        var next = what == "has a run" ? 14 : 15;
        WriteBatch(Record([Entry(issue), Entry(next)]));

        await RoundAsync();

        var entry = IssueOf(issue);
        Assert.Equal("skipped", (string)entry["state"]!);
        Assert.Equal(reason, (string)entry["reason"]!);
        Assert.Null(entry["terminal"]);
        Assert.Equal(Start, DateTimeOffset.Parse((string)entry["at"]!, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Null(ReadBatch()["paused"]);
        if (what == "no folder")
        {
            Assert.Empty(terminals.Starts); // The next one has no folder either.
            Assert.Equal("skipped", StateOf(next));
        }
        else
        {
            Assert.Equal([next], StartedIssues()); // BS11: the batch goes on in the same round.
        }
    }

    [Fact]
    public async Task Each_start_reads_the_board_again() // BS9
    {
        KnownSwitchboard();
        Batch(12, 14);

        await RoundAsync();
        File.WriteAllText(Path.Combine(bin, "prs.json"), """
            [{"number":240,"isDraft":true,"closingIssuesReferences":[{"number":14,"repository":{"name":"Switchboard","owner":{"login":"tinyrobotcompany"}}}],"url":"https://github.com/tinyrobotcompany/Switchboard/pull/240"}]
            """);
        await RoundAsync();

        Assert.Equal([12], StartedIssues());
        Assert.Equal("#14 is not ready: PR #240 is a draft.", (string)IssueOf(14)["reason"]!);
    }

    [Fact]
    public async Task The_issue_is_marked_starting_and_its_run_record_written_before_the_terminal_starts() // BS9 BS10
    {
        KnownSwitchboard();
        Batch(12);
        JsonObject? seen = null;
        var recorded = false;
        terminals.AfterStart = start =>
        {
            seen = IssueOf(12);
            recorded = File.Exists(Path.Combine(Runs, start.Id + ".json"));
            lock (terminals.Listed) terminals.Listed.Add(Terminal(start.Id!));
            return null;
        };

        await RoundAsync();

        var start = Assert.Single(terminals.Starts);
        Assert.Equal("starting", (string)seen!["state"]!);
        Assert.Equal(start.Id, (string)seen["terminal"]!);
        Assert.True(recorded);
    }

    [Theory]
    [InlineData(5, true)]
    [InlineData(65, false)]
    public async Task The_last_issue_of_a_batch_is_watched_for_its_first_minute(int seconds, bool fault) // BS5 BS6 BS12
    {
        KnownSwitchboard();
        Batch(12);
        await RoundAsync();
        var first = Assert.Single(terminals.Starts).Id;

        lock (terminals.Listed) terminals.Listed.RemoveAll(t => t.Id == first);
        clock.Now = Start.AddSeconds(seconds); // The first round that sees it missing.
        await RoundAsync();

        Assert.Equal(fault ? "failed" : "started", StateOf(12));
        if (fault)
        {
            Assert.NotNull(ReadBatch()["paused"]);
            Assert.Equal("Its Agent in Chief ended within a minute.", (string)ReadBatch()["paused"]!["reason"]!);
        }
        else
        {
            Assert.Null(ReadBatch()["paused"]); // Missing first after the minute is a normal end.
        }
    }

    [Theory]
    [InlineData(Repo, "started", false)]
    [InlineData("tinyrobotcompany/switchboard", "started", false)]
    [InlineData(Repo, "starting", false)]
    [InlineData(Repo, "failed", true)]
    public async Task An_issue_started_from_an_earlier_batch_is_never_started_again_from_a_later_one(string later, string earlier, bool starts) // BS5 BS11
    {
        KnownSwitchboard();
        var terminal = Guid.NewGuid().ToString("D");
        if (earlier == "starting") terminals.Listed.Add(Terminal(terminal)); // Settled as started, so the record stays readable.
        WriteBatch(Record([Entry(12, earlier, reason: earlier == "failed" ? "The Agent in Chief could not be started: disk full" : null, terminal: terminal)])); // Finished: its run has ended.
        WriteBatch(Record([Entry(12), Entry(14)], name: "coding-factory-A6-r6", repo: later, approvedAt: "2026-12-26T08:30:00.0000000+00:00"));

        await RoundAsync();

        if (starts)
        {
            Assert.Equal([12], StartedIssues()); // A failed issue may start again when Simon approves it again.
        }
        else
        {
            Assert.Equal("skipped", StateOf(12, "coding-factory-A6-r6"));
            Assert.Equal("#12 was already started from another batch.", (string)IssueOf(12, "coding-factory-A6-r6")["reason"]!);
            Assert.Equal([14], StartedIssues());
        }
    }

    [Theory]
    [InlineData(1, 2, 1)]
    [InlineData(0, 3, 2)]
    public async Task However_many_batches_wait_no_round_makes_a_third_run(int going, int batches, int starts) // BS7
    {
        for (var run = 0; run < going; run++) RunRecord(Guid.NewGuid().ToString("D"), 15, listed: true);
        var plans = new[] { "coding-factory", "other-plan", "third-plan" };
        var issues = new[] { 12, 14, 15 }; // With one run going it is #15's, and only two batches wait.
        for (var batch = 0; batch < batches; batch++)
        {
            KnownSwitchboard(plans[batch]);
            WriteBatch(Record([Entry(issues[batch])], name: $"{plans[batch]}-A6-r1", plan: plans[batch], approvedAt: $"2026-12-26T0{batch + 5}:00:00.0000000+00:00"));
        }

        await RoundAsync();

        Assert.Equal(starts, terminals.Starts.Count);
        Assert.Equal(2, terminals.Listed.Count);
        Assert.Equal("waiting", StateOf(issues[batches - 1], $"{plans[batches - 1]}-A6-r1")); // The newest lost the slot.
    }

    [Theory]
    [InlineData("two runs going")]
    [InlineData("paused")]
    public async Task Settling_happens_while_two_runs_go_and_while_a_batch_is_paused(string how) // BS6 BS10 BS12
    {
        KnownSwitchboard();
        KnownSwitchboard("other-plan");
        WriteBatch(Record([Entry(13 + 1), Entry(99)], name: "other-plan-A6-r1", plan: "other-plan"));
        await RoundAsync(); // This Switchboard starts #14.
        var started = Assert.Single(terminals.Starts).Id!;

        var crashed = Guid.NewGuid().ToString("D");
        WriteBatch(Record([Entry(12, "starting", terminal: crashed)]));
        if (how == "two runs going")
        {
            RunRecord(Guid.NewGuid().ToString("D"), 15, listed: true);
            RunRecord(Guid.NewGuid().ToString("D"), 13, listed: true);
        }
        else
        {
            var record = ReadBatch("other-plan-A6-r1");
            record["paused"] = new JsonObject { ["at"] = Start.ToString("O"), ["reason"] = "Simon paused it." };
            File.WriteAllText(Path.Combine(Batches, "other-plan-A6-r1.json"), record.ToJsonString());
        }

        lock (terminals.Listed) terminals.Listed.RemoveAll(t => t.Id == started); // #14 ends after 20 seconds.
        clock.Now = Start.AddSeconds(20);
        await RoundAsync();

        Assert.Equal("failed", StateOf(12)); // BS10, however many runs go.
        Assert.Equal("failed", StateOf(14, "other-plan-A6-r1")); // BS12, paused or not.
        Assert.Equal("Its Agent in Chief ended within a minute.", (string)IssueOf(14, "other-plan-A6-r1")["reason"]!);
        Assert.NotNull(ReadBatch("other-plan-A6-r1")["paused"]);
        Assert.Single(terminals.Starts);
    }

    [Fact]
    public async Task A_round_whose_listing_fails_settles_nothing() // BS6
    {
        KnownSwitchboard();
        Batch(12, 14);
        await RoundAsync();
        var before = File.ReadAllText(Path.Combine(Batches, Name + ".json"));

        clock.Now = Start.AddSeconds(10);
        terminals.ListFailure = new TerminalHostException("tmux did not answer");
        await RoundAsync();

        Assert.Equal(before, File.ReadAllText(Path.Combine(Batches, Name + ".json")));
        Assert.Equal("started", StateOf(12));
        Assert.Null(ReadBatch()["paused"]);
    }

    [Theory]
    [InlineData("removed")]
    [InlineData("paused")]
    public async Task A_change_Simon_makes_during_a_slow_board_read_is_never_undone(string change) // BS4 BS9 BS17
    {
        KnownSwitchboard();
        Batch(12, 14);
        FakeGh(loggedIn: true, delay: 0.6);

        var round = RoundAsync();
        await Eventually(() => Calls().Length > 0, "the board read");
        var record = ReadBatch();
        if (change == "removed")
        {
            record["issues"]![0]!["state"] = "removed";
            record["issues"]![0]!["reason"] = "Simon took it out.";
            record["issues"]![0]!["at"] = Start.ToString("O");
        }
        else
        {
            record["paused"] = new JsonObject { ["at"] = Start.ToString("O"), ["reason"] = "Simon paused it." };
        }

        File.WriteAllText(Path.Combine(Batches, Name + ".json"), record.ToJsonString());
        await round;

        AssertNothingStarted();
        if (change == "removed")
        {
            Assert.Equal("removed", StateOf(12));
            Assert.Equal("Simon took it out.", (string)IssueOf(12)["reason"]!);
        }
        else
        {
            Assert.Equal("waiting", StateOf(12));
            Assert.Equal("Simon paused it.", (string)ReadBatch()["paused"]!["reason"]!);
        }
    }

    [Fact]
    public async Task A_board_read_well_sets_the_count_back_to_zero() // BS13
    {
        KnownSwitchboard();
        Batch(13, 14, 12);
        FakeGh(loggedIn: false);
        for (var read = 0; read < 4; read++)
        {
            clock.Now = Start.AddSeconds(60 * read);
            await RoundAsync();
        }

        clock.Now = Start.AddSeconds(240);
        FakeGh(loggedIn: true);
        await RoundAsync(); // #13 is skipped and #14 starts: a good read.
        Assert.Equal([14], StartedIssues());

        FakeGh(loggedIn: false);
        for (var read = 0; read < 4; read++)
        {
            clock.Now = Start.AddSeconds(300 + (60 * read));
            await RoundAsync();
        }

        Assert.Null(ReadBatch()["paused"]);
        Assert.Equal("waiting", StateOf(12));
    }

    [Fact]
    public async Task The_count_of_unreadable_boards_starts_again_after_a_restart() // BS13
    {
        KnownSwitchboard();
        Batch(12);
        FakeGh(loggedIn: false);
        for (var read = 0; read < 4; read++)
        {
            clock.Now = Start.AddSeconds(60 * read);
            await RoundAsync();
        }

        Restart();
        var before = Calls().Length;
        await RoundAsync(); // The 60 seconds start again too: it reads at once.
        Assert.True(Calls().Length > before);
        for (var read = 1; read < 4; read++)
        {
            clock.Now = Start.AddSeconds(180 + (60 * read));
            await RoundAsync();
        }

        Assert.Null(ReadBatch()["paused"]);
        clock.Now = Start.AddSeconds(180 + 240);
        await RoundAsync();
        Assert.NotNull(ReadBatch()["paused"]);
    }

    [Fact]
    public async Task A_run_record_that_cannot_be_written_fails_the_issue_and_starts_nothing() // BS12 BS16
    {
        KnownSwitchboard();
        Batch(12, 14);
        Directory.CreateDirectory(Path.GetDirectoryName(Runs)!);
        File.WriteAllText(Runs, "not a folder"); // The run record cannot be written.

        await RoundAsync();

        Assert.Empty(terminals.Starts);
        Assert.Empty(terminals.Stops);
        Assert.Equal("failed", StateOf(12));
        Assert.StartsWith("The Agent in Chief could not be started: ", (string)IssueOf(12)["reason"]!, StringComparison.Ordinal);
        Assert.NotNull(ReadBatch()["paused"]);
        Assert.Equal("waiting", StateOf(14));
    }

    [Fact]
    public async Task A_started_issue_is_never_started_again_even_after_its_run_ends_or_a_restart() // BS10
    {
        KnownSwitchboard();
        Batch(12, 14);
        await RoundAsync();
        var first = Assert.Single(terminals.Starts).Id;

        lock (terminals.Listed) terminals.Listed.RemoveAll(t => t.Id == first);
        clock.Now = Start.AddMinutes(5); // It ran for 5 minutes, so it is no fault.
        Restart();
        await RoundAsync();
        await RoundAsync();

        Assert.Equal([12, 14], StartedIssues());
        Assert.Equal("started", StateOf(12));
    }

    [Fact]
    public async Task A_terminal_that_fails_to_start_fails_the_issue_and_pauses_the_batch() // BS12 BS16
    {
        KnownSwitchboard();
        Batch(12, 14);
        terminals.AfterStart = _ => new TerminalHostException("tmux refused the command");

        await RoundAsync();

        var start = Assert.Single(terminals.Starts);
        var entry = IssueOf(12);
        Assert.Equal("failed", (string)entry["state"]!);
        Assert.Equal("The Agent in Chief could not be started: tmux refused the command", (string)entry["reason"]!);
        var paused = ReadBatch()["paused"]!;
        Assert.Equal("The Agent in Chief could not be started: tmux refused the command", (string)paused["reason"]!);
        Assert.Equal(Start, DateTimeOffset.Parse((string)paused["at"]!, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal([start.Id!], terminals.Stops); // FR8's undo stops only the terminal it just failed to start.
        Assert.Empty(RunFiles());

        terminals.AfterStart = null;
        await RoundAsync();

        Assert.Single(terminals.Starts);
        Assert.Equal("waiting", StateOf(14));
    }

    [Theory]
    [InlineData(30, true)]
    [InlineData(60, true)]
    [InlineData(61, false)]
    public async Task A_run_that_ends_within_a_minute_pauses_the_batch(int seconds, bool fault) // BS12
    {
        KnownSwitchboard();
        Batch(12, 14);
        await RoundAsync();
        var first = Assert.Single(terminals.Starts).Id;

        lock (terminals.Listed) terminals.Listed.RemoveAll(t => t.Id == first);
        clock.Now = Start.AddSeconds(seconds);
        await RoundAsync();

        if (fault)
        {
            Assert.Equal("failed", StateOf(12));
            Assert.Equal("Its Agent in Chief ended within a minute.", (string)IssueOf(12)["reason"]!);
            Assert.Equal("Its Agent in Chief ended within a minute.", (string)ReadBatch()["paused"]!["reason"]!);
            Assert.Equal([12], StartedIssues());
            Assert.Equal("waiting", StateOf(14));
        }
        else
        {
            Assert.Equal("started", StateOf(12));
            Assert.Null(ReadBatch()["paused"]);
            Assert.Equal([12, 14], StartedIssues());
        }
    }

    [Fact]
    public async Task Resuming_goes_on_with_the_next_issue_and_never_retries_a_failed_one() // BS12
    {
        KnownSwitchboard();
        WriteBatch(Record([Entry(12, "failed", reason: "Its Agent in Chief ended within a minute.", terminal: Guid.NewGuid().ToString("D")), Entry(14)]));

        await RoundAsync();

        Assert.Equal([14], StartedIssues());
        Assert.Equal("failed", StateOf(12));
    }

    [Fact]
    public async Task A_board_that_cannot_be_read_consumes_nothing_and_is_tried_again_a_minute_later() // BS13
    {
        KnownSwitchboard();
        Batch(12);
        FakeGh(loggedIn: false);

        await RoundAsync();
        var reads = Calls().Length;
        Assert.True(reads > 0);
        Assert.Equal("waiting", StateOf(12));
        Assert.Null(IssueOf(12)["reason"]);
        Assert.Null(ReadBatch()["paused"]);

        clock.Now = Start.AddSeconds(59);
        await RoundAsync();
        Assert.Equal(reads, Calls().Length); // Not sooner than 60 seconds.

        clock.Now = Start.AddSeconds(60);
        FakeGh(loggedIn: true);
        await RoundAsync();
        Assert.Equal([12], StartedIssues());
    }

    [Theory]
    [InlineData("logged out", LoggedOut)]
    [InlineData("cut short", "tinyrobotcompany/Switchboard has more than 200 open issues or pull requests, so Switchboard cannot tell whether #12 is ready.")]
    public async Task Five_unreadable_boards_in_a_row_pause_the_batch(string what, string reason) // BS13
    {
        KnownSwitchboard();
        Batch(12);
        if (what == "logged out")
        {
            FakeGh(loggedIn: false);
        }
        else
        {
            var many = string.Join(",", Enumerable.Range(1000, 200).Select(n =>
                $$"""{"number":{{n}},"title":"x","labels":[],"body":"","url":"https://github.com/tinyrobotcompany/Switchboard/issues/{{n}}"}"""));
            FakeGh(loggedIn: true, issues: $"[{many}]");
        }

        for (var round = 0; round < 4; round++)
        {
            for (var second = 0; second < 60; second += 10) // Rounds held back by the 60 seconds do not count.
            {
                clock.Now = Start.AddSeconds((60 * round) + second);
                await RoundAsync();
            }
        }

        Assert.Null(ReadBatch()["paused"]);
        clock.Now = Start.AddSeconds(60 * 4);
        await RoundAsync();

        Assert.NotNull(ReadBatch()["paused"]);
        Assert.Equal(reason, (string)ReadBatch()["paused"]!["reason"]!);
        Assert.Equal("waiting", StateOf(12));
        AssertNothingStarted();
    }

    [Fact]
    public async Task A_batch_whose_board_fails_does_not_hold_up_another() // BS13
    {
        KnownSwitchboard();
        PlanIn("broken-plan", GitFolder("broken", "https://github.com/tinyrobotcompany/Broken.git"));
        WriteBatch(Record([Entry(7)], name: "broken-plan-A6-r1", plan: "broken-plan", repo: "tinyrobotcompany/Broken", approvedAt: "2026-12-26T07:00:00.0000000+00:00"));
        Batch(12);

        await RoundAsync();

        Assert.Equal([12], StartedIssues());
        Assert.Equal("waiting", StateOf(7, "broken-plan-A6-r1"));
    }

    [Fact]
    public async Task A_batch_whose_plan_is_unreadable_for_a_while_goes_on() // BS14
    {
        KnownSwitchboard();
        Batch(12);
        _ = app.Server;
        app.Get<PlanCatalog>().Refused("coding-factory");
        Assert.True(app.Get<PlanCatalog>().Find("coding-factory")!.Unreadable);

        await RoundAsync();

        Assert.Equal([12], StartedIssues());
    }

    // ---- Boundaries -------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("empty")] // A behaviour check only: an empty record also fails to parse, so it passes without the guard.
    [InlineData("a pipe")] // The regression test: without the guard, reading the pipe blocks the board.
    public async Task A_run_record_of_no_size_never_blocks_a_board_read(string what) // FR9 (Codex review of #251)
    {
        KnownSwitchboard();
        var terminal = Guid.NewGuid().ToString("D");
        Directory.CreateDirectory(Runs);
        var path = Path.Combine(Runs, terminal + ".json");
        if (what == "empty")
        {
            File.WriteAllText(path, "");
        }
        else
        {
            using var mkfifo = System.Diagnostics.Process.Start("mkfifo", path);
            await mkfifo.WaitForExitAsync();
            Assert.Equal(0, mkfifo.ExitCode);
        }

        lock (terminals.Listed) terminals.Listed.Add(Terminal(terminal)); // Listed, so its record is read.
        using var client = app.CreateLocalClient();
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/factory/board") { Content = new StringContent($$"""{"repo":"{{Repo}}"}""", Encoding.UTF8, "application/json") };
        request.Headers.Add("Origin", SwitchboardFactory.LocalOrigin);
        SwitchboardFactory.WithCookie(request, await app.SignInAsync(client));

        using var response = await client.SendAsync(request).WaitAsync(TimeSpan.FromSeconds(20)); // It never blocks.

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Only_files_named_as_batch_records_are_read() // BS15
    {
        KnownSwitchboard();
        Directory.CreateDirectory(Batches);
        foreach (var name in new[] { "Coding-factory-A6-r5", "coding-factory-A6-rx", "coding-factory-A7-r5", "-x-A6-r5", "coding_factory-A6-r5", "coding-factory-A6-r5.json.tmp" })
        {
            File.WriteAllText(Path.Combine(Batches, name + ".json"), Record([Entry(12)], name: name).ToJsonString());
        }

        File.WriteAllText(Path.Combine(Batches, "notes.txt"), "hello");
        Directory.CreateDirectory(Path.Combine(Batches, "coding-factory-A6-r9.json"));
        var elsewhere = Path.Combine(state.Root, "elsewhere.json");
        File.WriteAllText(elsewhere, Record([Entry(12)], name: "coding-factory-A6-r8").ToJsonString());
        File.CreateSymbolicLink(Path.Combine(Batches, "coding-factory-A6-r8.json"), elsewhere);
        ControlBatch();

        await RoundAsync();

        Assert.Equal([14], StartedIssues()); // Only the control.
        Assert.Equal(Record([Entry(12)], name: "coding-factory-A6-r8").ToJsonString(), File.ReadAllText(elsewhere));
    }
}
