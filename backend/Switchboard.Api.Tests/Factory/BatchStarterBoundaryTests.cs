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
/// The batch starter's boundaries and the regression tests of its review rounds (BS1 to BS18, #244): refused and
/// unreadable records, failed writes, restarts and errors, each kept to its batch.
/// </summary>
[UnsupportedOSPlatform("windows")]
public sealed class BatchStarterBoundaryTests : BatchStarterTestBase
{
    // ---- Boundaries -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Only_the_repository_and_the_issue_number_reach_gh() // BS15
    {
        KnownSwitchboard();
        Batch(12);

        await RoundAsync();

        Assert.Equal("started", StateOf(12));
        Assert.All(Calls(), call => Assert.Contains(call, new[]
        {
            "issue list --repo tinyrobotcompany/Switchboard --state open --limit 200 --json number,title,labels,body,url",
            "pr list --repo tinyrobotcompany/Switchboard --state open --limit 200 --json number,isDraft,closingIssuesReferences,url",
        }));
    }

    [Fact]
    public async Task A_round_runs_only_while_it_holds_the_lock_file() // BS17
    {
        KnownSwitchboard();
        Batch(12);
        Directory.CreateDirectory(Path.GetDirectoryName(LockFile)!);

        using (new FileStream(LockFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            await RoundAsync();
            AssertNothingStarted();
        }

        await RoundAsync();

        Assert.Equal([12], StartedIssues());
    }

    [Fact]
    public async Task A_round_that_fails_never_throws_and_logs_nothing_from_GitHub_or_the_plan() // BS12 BS18
    {
        KnownSwitchboard();
        var idea = (string)state.ReadPlan("coding-factory")["idea"]!;
        Batch(12, 14);
        terminals.ListFailure = new TerminalHostException("tmux did not answer");

        await RoundAsync(); // Does not throw.

        AssertNothingStarted();
        Assert.Equal("waiting", StateOf(12));

        // An unexpected error after the board was read, while starting: a fault, logged without GitHub's or the plan's words.
        terminals.ListFailure = null;
        terminals.AfterStart = _ => new IOException("disk full");
        await RoundAsync(); // Does not throw.

        Assert.NotEmpty(Calls());
        Assert.Equal("failed", StateOf(12));
        Assert.Equal("The Agent in Chief could not be started: disk full", (string)IssueOf(12)["reason"]!);
        Assert.NotNull(ReadBatch()["paused"]);
        Assert.NotEmpty(factory.Logs.Entries);
        foreach (var secret in new[] { "Ready one", "Acceptance criteria", idea })
        {
            Assert.DoesNotContain(factory.Logs.Entries, entry => entry.Contains(secret, StringComparison.Ordinal));
        }
    }

    [Theory]
    [MemberData(nameof(Unusable))]
    public async Task A_refused_record_is_never_changed_and_holds_every_batch(string what, string text) // BS2 BS3
    {
        KnownSwitchboard();
        Directory.CreateDirectory(Batches);
        var file = Path.Combine(Batches, Name + ".json");
        File.WriteAllText(file, text);
        ControlBatch();

        await RoundAsync();

        Assert.True(terminals.Starts.Count == 0, $"A record with {what} did not hold the other batches.");
        Assert.Empty(RunFiles());
        Assert.Equal("waiting", StateOf(14, "control-plan-A6-r1"));
        Assert.Equal(text, File.ReadAllText(file));
        Assert.Contains(factory.Logs.Entries, entry => entry.Contains(Name + ".json", StringComparison.Ordinal)); // Reported by name.
    }

    [Fact]
    public async Task A_refused_earlier_record_keeps_its_started_issues_from_starting_again() // BS3 BS11
    {
        KnownSwitchboard();
        var earlier = Record([Entry(12, "started", terminal: Guid.NewGuid().ToString("D"))]);
        earlier["extra"] = 1;
        var earlierFile = WriteBatch(earlier);
        WriteBatch(Record([Entry(12)], name: "coding-factory-A6-r6", approvedAt: "2026-12-26T08:30:00.0000000+00:00"));

        await RoundAsync();

        AssertNothingStarted(); // Held while r5 is refused.
        Assert.Equal("waiting", StateOf(12, "coding-factory-A6-r6"));

        earlier.Remove("extra");
        File.WriteAllText(earlierFile, earlier.ToJsonString());
        await RoundAsync();

        AssertNothingStarted();
        Assert.Equal("#12 was already started from another batch.", (string)IssueOf(12, "coding-factory-A6-r6")["reason"]!);
    }

    [Theory]
    [InlineData("the single start")]
    [InlineData("the batch start")]
    public async Task A_single_start_and_a_batch_start_share_the_slots_first_come_first_served(string first) // BS7
    {
        KnownSwitchboard();
        var other = Guid.NewGuid().ToString("D");
        RunRecord(other, 15, listed: true); // One slot is free.
        Batch(12);
        _ = app.Server;
        terminals.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        using var client = app.CreateLocalClient();
        var cookie = await app.SignInAsync(client);
        Task<HttpResponseMessage> Single()
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/api/factory/runs") { Content = new StringContent($$"""{"repo":"{{Repo}}","issue":14}""", Encoding.UTF8, "application/json") };
            request.Headers.Add("Origin", SwitchboardFactory.LocalOrigin);
            SwitchboardFactory.WithCookie(request, cookie);
            return client.SendAsync(request);
        }

        Task<HttpResponseMessage>? single = null;
        Task? round = null;
        var hold = terminals.Hold;
        try
        {
            if (first == "the single start")
            {
                single = Single();
                await Eventually(() => terminals.Starts.Count == 1, "the single start to hold the lock");
                round = RoundAsync();
            }
            else
            {
                round = RoundAsync();
                await Eventually(() => terminals.Starts.Count == 1, "the batch start to hold the lock");
                single = Single();
            }

            await Task.Delay(200); // The second one now waits for the lock.
        }
        finally
        {
            hold.TrySetResult(); // Never leave a start held, even when a check above fails.
        }

        using var response = await single!;
        await round!;
        terminals.Hold = null;

        Assert.Single(terminals.Starts);
        if (first == "the single start")
        {
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            Assert.Equal([14], StartedIssues());
            Assert.Equal("waiting", StateOf(12)); // It lost the slot, so it waits; it is not skipped.

            lock (terminals.Listed) terminals.Listed.RemoveAll(t => t.Id == other); // Control: a slot frees.
            await RoundAsync();
            Assert.Equal([14, 12], StartedIssues());
        }
        else
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal("Two Agent in Chief runs are going. Start this one when one of them ends.",
                (string)JsonNode.Parse(await response.Content.ReadAsStringAsync())!["message"]!);
            Assert.Equal([12], StartedIssues());
        }
    }

    [Fact]
    public async Task A_record_that_cannot_be_saved_starts_nothing_until_it_can() // BS4 BS9
    {
        KnownSwitchboard();
        var file = Batch(12);
        var before = File.ReadAllText(file);
        File.SetUnixFileMode(Batches, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            await RoundAsync();
            await RoundAsync();

            AssertNothingStarted();
            Assert.Equal(before, File.ReadAllText(file));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserExecute, File.GetUnixFileMode(Batches)); // BS1: it never adds a permission.
        }
        finally
        {
            File.SetUnixFileMode(Batches, OwnerOnlyFolder);
        }

        await RoundAsync(); // Nothing was kept in memory: the batch simply goes on.

        Assert.Equal([12], StartedIssues());
        Assert.Null(ReadBatch()["paused"]);
    }

    [Fact]
    public async Task A_start_whose_started_mark_cannot_be_saved_is_settled_by_the_listing() // BS4 BS6 BS10 BS12
    {
        KnownSwitchboard();
        Batch(12, 14);
        terminals.AfterStart = start =>
        {
            File.SetUnixFileMode(Batches, UnixFileMode.UserRead | UnixFileMode.UserExecute); // After the `starting` mark.
            lock (terminals.Listed) terminals.Listed.Add(Terminal(start.Id!));
            return null;
        };
        try
        {
            await RoundAsync();
            Assert.Equal("starting", StateOf(12));
        }
        finally
        {
            File.SetUnixFileMode(Batches, OwnerOnlyFolder);
        }

        // Simon takes #14 out meanwhile: the starter's own change for #12 never undoes his.
        var record = ReadBatch();
        record["issues"]![1]!["state"] = "removed";
        record["issues"]![1]!["reason"] = "Simon took it out.";
        File.WriteAllText(Path.Combine(Batches, Name + ".json"), record.ToJsonString());
        var markedAt = (string)IssueOf(12)["at"]!;
        terminals.AfterStart = null;
        clock.Now = Start.AddSeconds(10);
        await RoundAsync();

        var entry = IssueOf(12);
        Assert.Equal("started", (string)entry["state"]!); // Its terminal is listed: it is going.
        Assert.Equal(terminals.Starts[0].Id, (string)entry["terminal"]!);
        Assert.Equal(markedAt, (string)entry["at"]!); // It keeps its `at`.
        Assert.Null(ReadBatch()["paused"]);
        Assert.Equal("removed", StateOf(14));
        Assert.Equal([12], StartedIssues());

        lock (terminals.Listed) terminals.Listed.Clear(); // It ends 20 seconds in: a settled start is not watched.
        clock.Now = Start.AddSeconds(20);
        await RoundAsync();
        Assert.Equal("started", StateOf(12));
        Assert.Null(ReadBatch()["paused"]);
    }

    [Fact]
    public async Task A_lone_issue_left_starting_without_a_terminal_fails_and_pauses_so_the_batch_finishes() // BS5 BS6 BS10 BS12
    {
        KnownSwitchboard();
        WriteBatch(Record([Entry(12, "started", terminal: Guid.NewGuid().ToString("D")), Entry(14, "starting", terminal: Guid.NewGuid().ToString("D"))]));

        await RoundAsync();

        Assert.Equal("failed", StateOf(14));
        Assert.Equal("Its Agent in Chief did not start, or ended at once.", (string)IssueOf(14)["reason"]!);
        Assert.Equal("Its Agent in Chief did not start, or ended at once.", (string)ReadBatch()["paused"]!["reason"]!);
        AssertNothingStarted();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_issue_left_starting_by_a_crash_is_settled_by_the_listing_and_never_started(bool listed) // BS6 BS10 BS12
    {
        KnownSwitchboard();
        var terminal = Guid.NewGuid().ToString("D");
        if (listed) terminals.Listed.Add(Terminal(terminal));
        WriteBatch(Record([Entry(12, "starting", terminal: terminal), Entry(14)]));

        await RoundAsync();

        Assert.Empty(terminals.Stops); // Its terminal, if any, is left to Simon.
        if (listed)
        {
            Assert.Equal("started", StateOf(12));
            Assert.Equal([14], StartedIssues());
        }
        else
        {
            Assert.Equal("failed", StateOf(12));
            Assert.Equal("Its Agent in Chief did not start, or ended at once.", (string)IssueOf(12)["reason"]!);
            Assert.NotNull(ReadBatch()["paused"]);
            AssertNothingStarted();
        }
    }

    [Fact]
    public async Task After_a_restart_a_missing_terminal_is_a_normal_end() // BS12
    {
        KnownSwitchboard();
        Batch(12, 14);
        await RoundAsync();
        var first = Assert.Single(terminals.Starts).Id;

        Restart(); // A Mac restart ends every terminal.
        lock (terminals.Listed) terminals.Listed.RemoveAll(t => t.Id == first);
        clock.Now = Start.AddSeconds(20);
        await RoundAsync();

        Assert.Equal("started", StateOf(12));
        Assert.Null(ReadBatch()["paused"]);
        Assert.Equal([12, 14], StartedIssues());
    }

    [Fact]
    public async Task A_started_entry_this_Switchboard_did_not_start_is_not_watched() // BS12
    {
        KnownSwitchboard();
        WriteBatch(Record([Entry(12, "started", terminal: Guid.NewGuid().ToString("D"), at: Start.AddSeconds(-5)), Entry(14)]));

        await RoundAsync();

        Assert.Equal("started", StateOf(12));
        Assert.Null(ReadBatch()["paused"]);
        Assert.Equal([14], StartedIssues());
    }

    [Fact]
    public async Task A_batch_whose_plan_is_not_listed_waits_and_loses_nothing() // BS14
    {
        KnownSwitchboard();
        var file = WriteBatch(Record([Entry(14, "started", terminal: Guid.NewGuid().ToString("D")), Entry(12)], name: "gone-plan-A6-r3", plan: "gone-plan"));
        var before = File.ReadAllText(file);

        await RoundAsync();

        AssertNothingStarted();
        Assert.Equal(before, File.ReadAllText(file)); // Nothing is removed.

        PlanIn("gone-plan", GitFolder("switchboard", "https://github.com/tinyrobotcompany/Switchboard.git")); // It comes back.
        await Eventually(() => app.Get<PlanCatalog>().Find("gone-plan") is not null, "the plan to be read");
        await RoundAsync();

        Assert.Equal([12], StartedIssues());
    }


    [Fact]
    public async Task A_starting_issue_whose_run_record_is_there_counts_as_started_after_a_restart() // BS6 BS10 BS12
    {
        KnownSwitchboard();
        var terminal = Guid.NewGuid().ToString("D");
        RunRecord(terminal, 12, listed: false); // Its terminal started, then a restart ended it.
        WriteBatch(Record([Entry(12, "starting", terminal: terminal), Entry(14)]));

        await RoundAsync();

        Assert.Equal("started", StateOf(12));
        Assert.Null(ReadBatch()["paused"]);
        Assert.Equal([14], StartedIssues());
    }

    [Fact]
    public async Task A_refused_record_still_lets_other_batches_be_settled() // BS3 BS6
    {
        KnownSwitchboard();
        Directory.CreateDirectory(Batches);
        File.WriteAllText(Path.Combine(Batches, "old-plan-A6-r1.json"), "{");
        WriteBatch(Record([Entry(12, "starting", terminal: Guid.NewGuid().ToString("D")), Entry(14)]));

        await RoundAsync();

        Assert.Equal("failed", StateOf(12));
        Assert.NotNull(ReadBatch()["paused"]);
        AssertNothingStarted();
    }

    [Fact]
    public async Task Each_start_in_a_round_reads_the_board_for_itself() // BS9
    {
        KnownSwitchboard();
        KnownSwitchboard("other-plan");
        WriteBatch(Record([Entry(12)], name: "other-plan-A6-r2", plan: "other-plan", approvedAt: "2026-12-26T07:00:00.0000000+00:00"));
        WriteBatch(Record([Entry(14)]));
        terminals.AfterStart = start =>
        {
            // Once #12 starts, a draft pull request appears for #14.
            File.WriteAllText(Path.Combine(bin, "prs.json"), """
                [{"number":240,"isDraft":true,"closingIssuesReferences":[{"number":14,"repository":{"name":"Switchboard","owner":{"login":"tinyrobotcompany"}}}],"url":"https://github.com/tinyrobotcompany/Switchboard/pull/240"}]
                """);
            lock (terminals.Listed) terminals.Listed.Add(Terminal(start.Id!));
            return null;
        };

        await RoundAsync();

        Assert.Equal([12], StartedIssues());
        Assert.Equal("#14 is not ready: PR #240 is a draft.", (string)IssueOf(14)["reason"]!);
    }

    [Fact]
    public async Task A_batch_whose_plan_is_not_listed_is_still_settled() // BS6 BS14
    {
        KnownSwitchboard();
        WriteBatch(Record([Entry(12, "starting", terminal: Guid.NewGuid().ToString("D")), Entry(14)], name: "gone-plan-A6-r3", plan: "gone-plan"));

        await RoundAsync();

        Assert.Equal("failed", StateOf(12, "gone-plan-A6-r3"));
        Assert.NotNull(ReadBatch("gone-plan-A6-r3")["paused"]);
        Assert.Equal("waiting", StateOf(14, "gone-plan-A6-r3")); // Nothing is removed.
        AssertNothingStarted();
    }

    [Fact]
    public async Task A_board_read_never_removes_the_run_record_of_a_batch_start_under_way() // BS7
    {
        KnownSwitchboard();
        Batch(12);
        _ = app.Server;
        terminals.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        terminals.AfterStart = null; // Not listed until the start finishes.

        var round = RoundAsync();
        string[] files;
        try
        {
            await Eventually(() => terminals.Starts.Count == 1, "the batch start");
            using (var client = app.CreateLocalClient())
            {
                var request = new HttpRequestMessage(HttpMethod.Post, "/api/factory/board") { Content = new StringContent($$"""{"repo":"{{Repo}}"}""", Encoding.UTF8, "application/json") };
                request.Headers.Add("Origin", SwitchboardFactory.LocalOrigin);
                SwitchboardFactory.WithCookie(request, await app.SignInAsync(client));
                using var response = await client.SendAsync(request);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }

            files = RunFiles();
            lock (terminals.Listed) terminals.Listed.Add(Terminal(terminals.Starts[0].Id!));
        }
        finally
        {
            terminals.Hold.TrySetResult(); // Never leave a start held, even when a check above fails.
        }

        await round;
        Assert.Equal([terminals.Starts[0].Id + ".json"], files);
        Assert.Equal("started", StateOf(12));
    }


    [Fact]
    public async Task A_skip_that_cannot_be_saved_ends_the_round_for_that_batch() // BS4
    {
        KnownSwitchboard();
        Batch(13, 12); // #13 is not ready, so it would be skipped.
        File.SetUnixFileMode(Batches, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            await RoundAsync().WaitAsync(TimeSpan.FromSeconds(30)); // It ends.

            Assert.Equal(2, Calls().Length); // One board read (issues and pull requests), not one per pass.
            AssertNothingStarted();
        }
        finally
        {
            File.SetUnixFileMode(Batches, OwnerOnlyFolder);
        }
    }

    [Fact]
    public async Task A_run_record_of_a_starting_issue_outlives_board_reads_and_single_starts_until_it_is_settled() // BS10
    {
        KnownSwitchboard();
        var terminal = Guid.NewGuid().ToString("D");
        RunRecord(terminal, 12, listed: false); // Its terminal started; then a restart ended it.
        WriteBatch(Record([Entry(12, "starting", terminal: terminal), Entry(14)]));

        using (var client = app.CreateLocalClient())
        {
            var cookie = await app.SignInAsync(client);
            foreach (var (path, body) in new[] { ("/api/factory/board", $$"""{"repo":"{{Repo}}"}"""), ("/api/factory/runs", $$"""{"repo":"{{Repo}}","issue":15}""") })
            {
                var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
                request.Headers.Add("Origin", SwitchboardFactory.LocalOrigin);
                SwitchboardFactory.WithCookie(request, cookie);
                using var response = await client.SendAsync(request);
                Assert.True(response.IsSuccessStatusCode, path);
            }
        }

        Assert.Contains(terminal + ".json", RunFiles());
        await RoundAsync();

        Assert.Equal("started", StateOf(12));
        Assert.Null(ReadBatch()["paused"]);
    }

    [Fact]
    public async Task A_pipe_named_like_a_record_is_refused_without_being_opened() // BS3 BS15
    {
        KnownSwitchboard();
        Batch(12);
        var pipe = Path.Combine(Batches, "pipe-plan-A6-r1.json");
        using (var mkfifo = System.Diagnostics.Process.Start("mkfifo", pipe))
        {
            await mkfifo.WaitForExitAsync();
            Assert.Equal(0, mkfifo.ExitCode);
        }

        await RoundAsync().WaitAsync(TimeSpan.FromSeconds(30)); // It never blocks on the pipe.

        AssertNothingStarted(); // Refused, so it holds every batch.
        Assert.Contains(factory.Logs.Entries, entry => entry.Contains("pipe-plan-A6-r1.json", StringComparison.Ordinal));
    }


    // ---- Round 2 of the branch review (two-round-stop audit) -------------------------------------------------------

    [Theory]
    [InlineData("no folder")]
    [InlineData("started in another batch")]
    public async Task With_two_runs_going_no_check_skips_an_issue(string what) // BS9: every check is made at the start.
    {
        if (what == "no folder")
        {
            PlanIn("coding-factory", GitFolder("else", "https://github.com/someone/Else.git"));
        }
        else
        {
            KnownSwitchboard();
            WriteBatch(Record([Entry(12, "started", terminal: Guid.NewGuid().ToString("D"))], name: "coding-factory-A6-r6", approvedAt: "2026-12-26T09:00:00.0000000+00:00"));
        }

        RunRecord(Guid.NewGuid().ToString("D"), 14, listed: true);
        RunRecord(Guid.NewGuid().ToString("D"), 15, listed: true);
        WriteBatch(Record([Entry(12)]));

        await RoundAsync();

        Assert.Equal("waiting", StateOf(12));
        Assert.Empty(terminals.Starts);
    }

    [Fact]
    public async Task A_resumed_batch_counts_unreadable_boards_from_zero_again() // BS13
    {
        KnownSwitchboard();
        Batch(12);
        FakeGh(loggedIn: false);
        for (var read = 0; read < 5; read++)
        {
            clock.Now = Start.AddSeconds(60 * read);
            await RoundAsync();
        }

        Assert.NotNull(ReadBatch()["paused"]);
        var resumed = ReadBatch();
        resumed["paused"] = null; // Simon resumes it in the Plan tab.
        WriteBatch(resumed);

        clock.Now = Start.AddSeconds(60 * 5);
        await RoundAsync(); // One more unreadable board.

        Assert.Null(ReadBatch()["paused"]);
    }

    [Fact]
    public async Task The_message_of_an_unforeseen_terminal_error_never_reaches_a_single_start() // FR8: single starts unchanged.
    {
        KnownSwitchboard();
        terminals.Failure = new NotSupportedException("an internal detail");
        using var client = app.CreateLocalClient();
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/factory/runs") { Content = new StringContent($$"""{"repo":"{{Repo}}","issue":12}""", Encoding.UTF8, "application/json") };
        request.Headers.Add("Origin", SwitchboardFactory.LocalOrigin);
        SwitchboardFactory.WithCookie(request, await app.SignInAsync(client));

        using var response = await client.SendAsync(request);

        Assert.DoesNotContain("could not be started", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal); // Not turned into FR8's sentence.
        Assert.Empty(terminals.Stops); // Nor undone: unforeseen errors are not FR8's to handle.
    }

    [Fact]
    public async Task A_failed_listing_while_starting_one_batch_does_not_hold_up_another() // BS13
    {
        KnownSwitchboard();
        WriteBatch(Record([Entry(14)], name: "coding-factory-A6-r6", approvedAt: "2026-12-26T07:00:00.0000000+00:00"));
        Batch(12);
        var listings = 0;
        terminals.ListHook = () => ++listings == 2 ? new TerminalHostException("tmux failed once") : null; // The older batch's start.

        await RoundAsync();

        Assert.Equal("waiting", StateOf(14, "coding-factory-A6-r6"));
        Assert.Equal([12], StartedIssues());
    }

    // ---- Round 3 of the branch review ------------------------------------------------------------------------------

    [Fact]
    public async Task A_record_that_cannot_be_read_mid_round_lets_nothing_start_that_it_might_hold() // BS11
    {
        KnownSwitchboard();
        WriteBatch(Record([Entry(12)], name: "coding-factory-A6-r6", approvedAt: "2026-12-26T07:00:00.0000000+00:00"));
        WriteBatch(Record([Entry(12, "started", terminal: Guid.NewGuid().ToString("D"))])); // Its run has ended.
        var listings = 0;
        terminals.ListHook = () =>
        {
            if (++listings == 2) File.WriteAllText(Path.Combine(Batches, Name + ".json"), "{"); // Unreadable from now on.
            return null;
        };

        await RoundAsync();

        Assert.Equal("waiting", StateOf(12, "coding-factory-A6-r6"));
        Assert.Empty(terminals.Starts);
    }

    [Fact]
    public async Task A_record_with_a_repeated_field_is_refused_and_single_starts_wait() // BS3, FR16: it may hold the issue
    {
        KnownSwitchboard();
        Directory.CreateDirectory(Batches);
        var text = Record([Entry(12)]).ToJsonString();
        File.WriteAllText(Path.Combine(Batches, Name + ".json"), "{\"name\":\"" + Name + "\"," + text[1..]);
        RunRecord(Guid.NewGuid().ToString("D"), 15, listed: false); // An ended run, so its record is due to be removed.

        await RoundAsync(); // Does not throw.

        Assert.Empty(terminals.Starts);
        Assert.Contains(factory.Logs.Entries, entry => entry.Contains(Name + ".json", StringComparison.Ordinal));
        using var client = app.CreateLocalClient();
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/factory/runs") { Content = new StringContent($$"""{"repo":"{{Repo}}","issue":14}""", Encoding.UTF8, "application/json") };
        request.Headers.Add("Origin", SwitchboardFactory.LocalOrigin);
        SwitchboardFactory.WithCookie(request, await app.SignInAsync(client));
        using var response = await client.SendAsync(request);
        Assert.Equal(System.Net.HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("A batch cannot be read, so #14 cannot be started now.", await response.Content.ReadAsStringAsync());
        Assert.Empty(terminals.Starts);
    }

    [Fact]
    public async Task A_long_reason_is_cut_so_the_record_stays_readable() // BS4
    {
        KnownSwitchboard();
        Batch(12, 14);
        terminals.Failure = new TerminalHostException(new string('x', 70_000));

        await RoundAsync();

        Assert.Equal("failed", StateOf(12));
        Assert.True(((string)IssueOf(12)["reason"]!).Length <= 500);
        Assert.True(((string)ReadBatch()["paused"]!["reason"]!).Length <= 500);
    }

    [Fact]
    public async Task A_pause_that_cannot_be_saved_keeps_the_count_and_the_minute() // BS13
    {
        KnownSwitchboard();
        Batch(12);
        FakeGh(loggedIn: false);
        for (var read = 0; read < 4; read++)
        {
            clock.Now = Start.AddSeconds(60 * read);
            await RoundAsync();
        }

        File.SetUnixFileMode(Batches, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            clock.Now = Start.AddSeconds(240);
            await RoundAsync(); // The fifth: its pause cannot be written.
            var calls = Calls().Length;
            clock.Now = Start.AddSeconds(250);
            await RoundAsync();

            Assert.Equal(calls, Calls().Length); // Still no sooner than 60 seconds.
            File.SetUnixFileMode(Batches, OwnerOnlyFolder);
            clock.Now = Start.AddSeconds(300);
            await RoundAsync(); // The sixth: the count was kept, so it pauses now.
            Assert.NotNull(ReadBatch()["paused"]);
        }
        finally
        {
            File.SetUnixFileMode(Batches, OwnerOnlyFolder);
        }
    }

    [Fact]
    public async Task A_start_cancelled_from_inside_is_a_fault() // BS12
    {
        KnownSwitchboard();
        Batch(12, 14);
        terminals.AfterStart = _ => new TaskCanceledException("an inner timeout"); // The start alone fails.

        await RoundAsync();

        Assert.Equal("failed", StateOf(12));
        Assert.NotNull(ReadBatch()["paused"]);
        Assert.Empty(RunFiles());
    }
}
