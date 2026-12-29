using System.Text;
using Switchboard.Application.Sessions;
using Switchboard.Domain.Sessions;
using Switchboard.Infrastructure.Logs;

namespace Switchboard.Infrastructure.Tests.Logs;

/// <summary>Integration tests: a real follower on temporary log folders.</summary>
public sealed class SessionLogFollowerTests : IDisposable
{
    private const string ClaudeId = "69041085-fbe6-4588-a58e-b6b93c29f697";
    private const string CodexId = "01a232ef-4967-7f02-af00-ba44c25cd040";

    // Lines both readers turn into exactly one event that keeps the line as its raw text.
    private static string Line(string name) => $"{{\"type\":\"probe\",\"name\":\"{name}\"}}";

    private readonly LogTree tree = new();
    private readonly RecordingSink sink = new();

    public void Dispose() => tree.Dispose();

    private SessionLogFollower Follower(
        ISessionEventSink? to = null, Action<SessionLogFault>? onFault = null, long? maxLineBytes = null, TimeSpan? startupWindow = null) => new(
        new SessionLogFollowerOptions
        {
            ClaudeProjectsRoot = tree.ClaudeRoot,
            CodexSessionsRoot = tree.CodexRoot,
            StartupWindow = startupWindow ?? new SessionLogFollowerOptions().StartupWindow,
            MaxLineBytes = maxLineBytes ?? new SessionLogFollowerOptions().MaxLineBytes,
        },
        to ?? sink,
        onFault);

    [Fact]
    public async Task Reads_recent_files_at_start_with_the_session_id_from_the_file_name()
    {
        LogTree.Write(tree.ClaudeFile(ClaudeId), Line("claude") + "\n");
        LogTree.Write(tree.CodexFile(CodexId), Line("codex") + "\n");

        await using var follower = Follower();
        await follower.StartAsync();

        await sink.WaitForRawAsync(Line("claude"));
        await sink.WaitForRawAsync(Line("codex"));
        Assert.Equal(ClaudeId, sink.Events.Single(e => e.Raw == Line("claude")).SessionId);
        Assert.Equal(CodexId, sink.Events.Single(e => e.Raw == Line("codex")).SessionId);
    }

    [Fact]
    public async Task Uses_the_reader_of_each_tool()
    {
        LogTree.Write(tree.ClaudeFile(ClaudeId), "{\"type\":\"ai-title\",\"aiTitle\":\"Claude title\"}\n");
        LogTree.Write(tree.CodexFile(CodexId), "not json\n");

        await using var follower = Follower();
        await follower.StartAsync();

        await sink.WaitForRawAsync("not json");
        await sink.WaitForRawAsync("{\"type\":\"ai-title\",\"aiTitle\":\"Claude title\"}");
        Assert.Contains(sink.Events, e => e.Payload is TitleChanged { Title: "Claude title" });
        Assert.Contains(sink.Events, e => e.SessionId == CodexId && e.Payload is UnrecognisedLine);
    }

    [Fact]
    public async Task Appended_lines_arrive_once_and_in_order()
    {
        var claude = tree.ClaudeFile(ClaudeId);
        var codex = tree.CodexFile(CodexId);
        LogTree.Write(claude, Line("c1") + "\n");
        LogTree.Write(codex, Line("x1") + "\n");
        await using var follower = Follower();
        await follower.StartAsync();
        await sink.WaitForRawAsync(Line("c1"));

        LogTree.Append(claude, Line("c2") + "\n" + Line("c3") + "\n");
        LogTree.Append(codex, Line("x2") + "\n");

        await sink.WaitForRawAsync(Line("c3"));
        await sink.WaitForRawAsync(Line("x2"));
        Assert.Equal(
            [Line("c1"), Line("c2"), Line("c3")],
            sink.Events.Where(e => e.SessionId == ClaudeId).Select(e => e.Raw));
        Assert.Equal([Line("x1"), Line("x2")], sink.Events.Where(e => e.SessionId == CodexId).Select(e => e.Raw));
    }

    [Fact]
    public async Task A_partial_line_waits_for_its_newline()
    {
        var path = tree.ClaudeFile(ClaudeId);
        LogTree.Write(path, Line("first") + "\n");
        await using var follower = Follower();
        await follower.StartAsync();
        await sink.WaitForRawAsync(Line("first"));

        var partial = Line("second");
        LogTree.Append(path, partial[..10]);
        await Task.Delay(TimeSpan.FromSeconds(1.5)); // Three polls.
        Assert.Single(sink.Events);

        LogTree.Append(path, partial[10..] + "\n");
        await sink.WaitForRawAsync(partial);
        Assert.Equal(2, sink.Events.Count);
    }

    [Fact]
    public async Task A_character_split_across_writes_is_decoded_whole()
    {
        var path = tree.CodexFile(CodexId);
        LogTree.Write(path, "");
        await using var follower = Follower();
        await follower.StartAsync();

        var line = Line("café");
        var bytes = Encoding.UTF8.GetBytes(line + "\n");
        var split = Encoding.UTF8.GetByteCount(line[..line.IndexOf('é')]) + 1; // Inside the two-byte é.
        LogTree.AppendBytes(path, bytes[..split]);
        await Task.Delay(TimeSpan.FromSeconds(1));
        LogTree.AppendBytes(path, bytes[split..]);

        await sink.WaitForRawAsync(line);
        Assert.Single(sink.Events);
    }

    [Fact]
    public async Task Line_endings_and_empty_lines_are_not_part_of_the_raw_text()
    {
        LogTree.Write(tree.CodexFile(CodexId), Line("one") + "\r\n\n" + Line("two") + "\n");

        await using var follower = Follower();
        await follower.StartAsync();

        await sink.WaitForRawAsync(Line("two"));
        Assert.Equal([Line("one"), Line("two")], sink.Raws);
    }

    [Fact]
    public async Task A_new_file_is_followed()
    {
        await using var follower = Follower();
        await follower.StartAsync();

        LogTree.Write(tree.ClaudeFile(ClaudeId, project: "-Users-example-other"), Line("new claude") + "\n");
        LogTree.Write(tree.CodexFile(CodexId, day: "2026/12/04"), Line("new codex") + "\n");

        await sink.WaitForRawAsync(Line("new claude"));
        await sink.WaitForRawAsync(Line("new codex"));
    }

    [Fact]
    public async Task A_truncated_file_rebuilds_its_session()
    {
        var path = tree.ClaudeFile(ClaudeId);
        LogTree.Write(path, Line("old one") + "\n" + Line("old two") + "\n");
        await using var follower = Follower();
        await follower.StartAsync();
        await sink.WaitForRawAsync(Line("old two"));

        File.WriteAllText(path, Line("new") + "\n");

        await sink.WaitForRawAsync(Line("new"));
        Assert.Equal(
            [
                $"replace:{ClaudeId}",
                $"event:{ClaudeId}:{Line("old one")}",
                $"event:{ClaudeId}:{Line("old two")}",
                $"replace:{ClaudeId}",
                $"event:{ClaudeId}:{Line("new")}",
            ],
            sink.Log);
    }

    [Fact]
    public async Task A_file_truncated_to_empty_clears_its_session()
    {
        var path = tree.ClaudeFile(ClaudeId);
        LogTree.Write(path, Line("old") + "\n");
        await using var follower = Follower();
        await follower.StartAsync();
        await sink.WaitForRawAsync(Line("old"));

        File.WriteAllText(path, "");

        await sink.WaitForAsync(log => log.Count(entry => entry == $"replace:{ClaudeId}") == 2);
        Assert.Equal([$"replace:{ClaudeId}", $"event:{ClaudeId}:{Line("old")}", $"replace:{ClaudeId}"], sink.Log);
    }

    [Fact]
    public async Task A_file_emptied_then_rewritten_clears_its_session_once()
    {
        var path = tree.ClaudeFile(ClaudeId);
        LogTree.Write(path, Line("old") + "\n");
        await using var follower = Follower();
        await follower.StartAsync();
        await sink.WaitForRawAsync(Line("old"));
        File.WriteAllText(path, "");
        await sink.WaitForAsync(log => log.Count(entry => entry == $"replace:{ClaudeId}") == 2);

        File.WriteAllText(path, Line("new") + "\n");

        await sink.WaitForRawAsync(Line("new"));
        Assert.Equal(
            [$"replace:{ClaudeId}", $"event:{ClaudeId}:{Line("old")}", $"replace:{ClaudeId}", $"event:{ClaudeId}:{Line("new")}"],
            sink.Log);
    }

    [Fact]
    public async Task Unknown_files_are_skipped()
    {
        LogTree.Write(Path.Combine(tree.ClaudeRoot, "stray.jsonl"), Line("claude root file") + "\n");
        LogTree.Write(Path.Combine(tree.ClaudeRoot, "-Users-example-demo", "notes.txt"), Line("not jsonl") + "\n");
        LogTree.Write(Path.Combine(tree.ClaudeRoot, "-Users-example-demo", ClaudeId, "subagents", "notes.jsonl"), Line("not an agent") + "\n");
        LogTree.Write(Path.Combine(tree.CodexRoot, "2026", "12", "03", "history.jsonl"), Line("not a rollout") + "\n");
        LogTree.Write(Path.Combine(tree.CodexRoot, "rollout-2026-12-03T10-00-00-" + CodexId + ".jsonl"), Line("no day") + "\n");
        LogTree.Write(tree.CodexFile("not-a-uuid"), Line("no uuid") + "\n");
        LogTree.Write(tree.ClaudeSubAgentFile("33333333-3333-3333-3333-333333333333", "orphan"), Line("no session file") + "\n");
        var main = tree.ClaudeFile(ClaudeId);
        LogTree.Write(main, Line("main at start") + "\n");
        await using var follower = Follower();
        await follower.StartAsync();
        await sink.WaitForRawAsync(Line("main at start"));

        await Task.Delay(TimeSpan.FromSeconds(1));
        LogTree.Append(main, Line("main later") + "\n");
        await sink.WaitForRawAsync(Line("main later"));

        Assert.Equal([Line("main at start"), Line("main later")], sink.Raws);
    }

    [Fact]
    public async Task The_sub_agents_of_a_followed_session_are_read_as_its_sub_agents()
    {
        // Issue #30: sub-agents of the Agent tool, and of workflow runs, each in their own file.
        const string Run = "wf_5e081a67-ab2";
        LogTree.Write(tree.ClaudeFile(ClaudeId), Line("main") + "\n");
        LogTree.Write(tree.ClaudeSubAgentFile(ClaudeId, "a1"), Line("agent at start") + "\n");
        LogTree.Write(Path.ChangeExtension(tree.ClaudeSubAgentFile(ClaudeId, "a1"), ".meta.json"),
            "{\"agentType\":\"web-fetch\",\"description\":\"Read the docs\",\"model\":\"claude-haiku-5-5\"}");
        await using var follower = Follower();
        await follower.StartAsync();
        await sink.WaitForRawAsync(Line("agent at start"));

        LogTree.Write(tree.ClaudeWorkflowScript(ClaudeId, "skill-audit", Run), "export const meta = {}");
        LogTree.Write(Path.ChangeExtension(tree.ClaudeWorkflowAgentFile(ClaudeId, Run, "w1"), ".meta.json"),
            "{\"agentType\":\"workflow-subagent\",\"description\":\"review:0\",\"workflowPhase\":\"Review\"}");
        LogTree.Write(tree.ClaudeWorkflowAgentFile(ClaudeId, Run, "w1"), Line("workflow agent") + "\n");

        await sink.WaitForRawAsync(Line("workflow agent"));
        Assert.Equal(1, sink.Events.Count(e => e.Payload is SubAgentStarted { Description: "Read the docs" } && e.AgentId == "a1"));
        var started = Assert.Single(sink.Events, e => e.AgentId == "w1" && e.Payload is SubAgentStarted);
        Assert.Equal(new SubAgentStarted("review:0", "workflow-subagent", null, null, Run, "Review", "skill-audit"), started.Payload);
        Assert.All(sink.Events, e => Assert.Equal(ClaudeId, e.SessionId));
        Assert.Equal(1, sink.Log.Count(entry => entry == $"replace:{ClaudeId}")); // Sub-agents never empty their session.
    }

    [Fact]
    public async Task The_sub_agents_of_an_older_session_wait_for_it_and_are_not_older_sessions_themselves()
    {
        var old = tree.ClaudeFile(ClaudeId);
        tree.WriteOld(old, Line("old main") + "\n");
        tree.WriteOld(tree.ClaudeSubAgentFile(ClaudeId, "a1"), Line("old agent") + "\n");
        await using var follower = Follower();
        await follower.StartAsync();
        Assert.Equal(1, follower.Remaining);

        await Task.Delay(TimeSpan.FromSeconds(1));
        Assert.Empty(sink.Raws);

        Assert.Equal(new OlderSessionsPage(Loaded: 1, Remaining: 0), await follower.LoadAsync(1, CancellationToken.None));
        await sink.WaitForRawAsync(Line("old agent"));
        Assert.Equal("a1", sink.Events.Single(e => e.Raw == Line("old agent")).AgentId);
    }

    [Fact]
    public async Task A_meta_file_written_after_the_last_line_still_describes_the_sub_agent()
    {
        // Codex review of #154: nothing more is appended to the log, yet its description arrives.
        var agent = tree.ClaudeSubAgentFile(ClaudeId, "a1");
        LogTree.Write(tree.ClaudeFile(ClaudeId), Line("main") + "\n");
        LogTree.Write(agent, Line("only line") + "\n");
        await using var follower = Follower();
        await follower.StartAsync();
        await sink.WaitForRawAsync(Line("only line"));

        LogTree.Write(Path.ChangeExtension(agent, ".meta.json"), "{\"description\":\"Late description\"}");

        await sink.WaitForAsync(_ => sink.Events.Any(e => e.AgentId == "a1" && e.Payload is SubAgentStarted { Description: "Late description" }));
    }

    [Fact]
    public async Task A_sub_agent_file_read_again_from_the_start_replaces_only_that_sub_agent()
    {
        var agent = tree.ClaudeSubAgentFile(ClaudeId, "a1");
        LogTree.Write(tree.ClaudeFile(ClaudeId), Line("main") + "\n");
        LogTree.Write(agent, Line("first try") + "\n");
        await using var follower = Follower();
        await follower.StartAsync();
        await sink.WaitForRawAsync(Line("first try"));

        LogTree.Write(agent, Line("rewritten") + "\n");

        await sink.WaitForRawAsync(Line("rewritten"));
        Assert.Equal(1, sink.Log.Count(entry => entry == $"replace:{ClaudeId}"));
        Assert.Equal(2, sink.Log.Count(entry => entry == $"replace:{ClaudeId}:a1"));
    }

    [Fact]
    public async Task Only_files_changed_in_the_last_24_hours_load_at_start()
    {
        var recent = tree.CodexFile(CodexId);
        var old = tree.ClaudeFile(ClaudeId);
        LogTree.Write(recent, Line("recent") + "\n");
        LogTree.Write(old, Line("old") + "\n");
        LogTree.MakeOld(old);

        await using var follower = Follower();
        await follower.StartAsync();
        await sink.WaitForRawAsync(Line("recent"));
        await Task.Delay(TimeSpan.FromSeconds(1));

        Assert.Equal([Line("recent")], sink.Raws);
    }

    [Fact]
    public async Task Older_sessions_load_on_demand_newest_first_in_pages()
    {
        // Issue #72: start-up stays at 24 hours; older sessions load when Simon asks, newest first.
        tree.WriteOld(tree.ClaudeFile("11111111-1111-1111-1111-111111111111"), Line("five days") + "\n", DateTime.UtcNow.AddDays(-5));
        tree.WriteOld(tree.ClaudeFile("22222222-2222-2222-2222-222222222222"), Line("three days") + "\n", DateTime.UtcNow.AddDays(-3));
        tree.WriteOld(tree.CodexFile(CodexId), Line("four days") + "\n", DateTime.UtcNow.AddDays(-4));
        await using var follower = Follower();
        await follower.StartAsync();
        Assert.Equal(3, follower.Remaining);
        Assert.Empty(sink.Raws);

        Assert.Equal(new OlderSessionsPage(Loaded: 2, Remaining: 1), await follower.LoadAsync(2, CancellationToken.None));
        Assert.Equal([Line("three days"), Line("four days")], sink.Raws);

        Assert.Equal(new OlderSessionsPage(Loaded: 1, Remaining: 0), await follower.LoadAsync(2, CancellationToken.None));
        Assert.Equal(new OlderSessionsPage(Loaded: 0, Remaining: 0), await follower.LoadAsync(2, CancellationToken.None));
        Assert.Equal([Line("three days"), Line("four days"), Line("five days")], sink.Raws);
    }

    [Fact]
    public async Task Two_pages_asked_for_at_once_load_two_different_pages()
    {
        tree.WriteOld(tree.ClaudeFile("11111111-1111-1111-1111-111111111111"), Line("older") + "\n", DateTime.UtcNow.AddDays(-5));
        tree.WriteOld(tree.ClaudeFile("22222222-2222-2222-2222-222222222222"), Line("newer") + "\n", DateTime.UtcNow.AddDays(-3));
        await using var follower = Follower();
        await follower.StartAsync();

        var pages = await Task.WhenAll(follower.LoadAsync(1, CancellationToken.None), follower.LoadAsync(1, CancellationToken.None));

        Assert.Equal([1, 1], pages.Select(page => page.Loaded));
        Assert.Equal(0, follower.Remaining);
        Assert.Equal([Line("newer"), Line("older")], sink.Raws);
    }

    [Fact]
    public async Task A_page_cancelled_while_waiting_for_another_loads_nothing() // TT4
    {
        tree.WriteOld(tree.ClaudeFile("11111111-1111-1111-1111-111111111111"), Line("older") + "\n", DateTime.UtcNow.AddDays(-5));
        tree.WriteOld(tree.ClaudeFile("22222222-2222-2222-2222-222222222222"), Line("newer") + "\n", DateTime.UtcNow.AddDays(-3));
        using var release = new ManualResetEventSlim();
        var holding = new HoldingSink(sink, Line("newer"), () => { }, "never arrives", release);
        await using var follower = Follower(holding);
        await follower.StartAsync();
        var first = follower.LoadAsync(1, CancellationToken.None);
        await sink.WaitForRawAsync(Line("newer")); // The first page is reading.

        using var gone = new CancellationTokenSource();
        var second = follower.LoadAsync(1, gone.Token);
        await gone.CancelAsync(); // The browser went away while it waited.

        // TT4: the second page ends while the first still holds, so no machine is too slow for it; the guard only
        // ends a broken test (a TimeoutException fails it).
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second.WaitAsync(TimeSpan.FromMinutes(1)));
        release.Set();
        Assert.Equal(1, (await first).Loaded);
        Assert.Equal(1, follower.Remaining); // The second page was never read.
    }

    [Fact]
    public async Task A_page_that_has_started_finishes_even_if_its_caller_goes_away()
    {
        tree.WriteOld(tree.ClaudeFile(ClaudeId), Line("old one") + "\n" + Line("old two") + "\n");
        using var gone = new CancellationTokenSource();
        var holding = new HoldingSink(sink, Line("old one"), () => gone.Cancel(), "never arrives", new ManualResetEventSlim(true));
        await using var follower = Follower(holding);
        await follower.StartAsync();

        var page = await follower.LoadAsync(1, gone.Token);

        Assert.Equal(1, page.Loaded);
        Assert.Equal([Line("old one"), Line("old two")], sink.Raws); // Read in full, never half.
    }

    [Fact]
    public async Task The_count_of_older_sessions_stays_consistent_while_pages_load()
    {
        for (var i = 0; i < 30; i++)
        {
            tree.WriteOld(tree.ClaudeFile($"{i:00000000}-1111-1111-1111-111111111111"), Line($"old {i}") + "\n", DateTime.UtcNow.AddDays(-2 - i));
        }

        await using var follower = Follower();
        await follower.StartAsync();
        var counts = new List<int>();
        var loading = Task.WhenAll(Enumerable.Range(0, 30).Select(_ => follower.LoadAsync(1, CancellationToken.None)));
        while (!loading.IsCompleted)
        {
            counts.Add(follower.Remaining);
        }

        await loading;
        Assert.All(counts, count => Assert.InRange(count, 0, 30));
        Assert.Equal(counts.OrderByDescending(c => c), counts); // Never goes back up.
        Assert.Equal(0, follower.Remaining);
    }

    [Fact]
    public async Task A_loaded_older_session_follows_live_updates_like_a_recent_one()
    {
        var old = tree.ClaudeFile(ClaudeId);
        tree.WriteOld(old, Line("old") + "\n");
        await using var follower = Follower();
        await follower.StartAsync();
        await follower.LoadAsync(10, CancellationToken.None);

        LogTree.Append(old, Line("new") + "\n");

        await sink.WaitForRawAsync(Line("new"));
        Assert.Equal([Line("old"), Line("new")], sink.Raws);
    }

    [Fact]
    public async Task A_page_counts_only_what_it_read_and_keeps_an_unreadable_session_for_later()
    {
        if (OperatingSystem.IsWindows())
        {
            return; // Unix file modes only.
        }

        var locked = tree.ClaudeFile(ClaudeId);
        tree.WriteOld(locked, Line("locked") + "\n");
        await using var follower = Follower();
        await follower.StartAsync();
        File.SetUnixFileMode(locked, UnixFileMode.None);
        try
        {
            Assert.Equal(new OlderSessionsPage(Loaded: 0, Remaining: 1), await follower.LoadAsync(10, CancellationToken.None));

            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            Assert.Equal(new OlderSessionsPage(Loaded: 1, Remaining: 0), await follower.LoadAsync(10, CancellationToken.None));
            Assert.Equal([Line("locked")], sink.Raws);
        }
        finally
        {
            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    [Fact]
    public async Task Live_files_keep_updating_while_an_older_page_is_delivered()
    {
        var live = tree.CodexFile(CodexId);
        LogTree.Write(live, Line("live") + "\n");
        tree.WriteOld(tree.ClaudeFile(ClaudeId), Line("old one") + "\n" + Line("old two") + "\n");
        // Holds the older page in the middle of its delivery until the live line has arrived (or 5 s).
        var holding = new HoldingSink(sink, Line("old one"), () => LogTree.Append(live, Line("live later") + "\n"), Line("live later"));
        await using var follower = Follower(holding);
        await follower.StartAsync();
        await sink.WaitForRawAsync(Line("live"));

        await follower.LoadAsync(10, CancellationToken.None);

        Assert.Equal([Line("live"), Line("old one"), Line("live later"), Line("old two")], sink.Raws);
    }

    /// <summary>
    /// Delivers to an inner sink; on one line it runs an action, then waits until another line arrives, or
    /// <paramref name="release"/> is set, or 5 s.
    /// </summary>
    private sealed class HoldingSink(RecordingSink inner, string holdOn, Action meanwhile, string until, ManualResetEventSlim? release = null)
        : ISessionEventSink
    {
        public void Receive(SessionEvent sessionEvent)
        {
            inner.Receive(sessionEvent);
            if (sessionEvent.Raw == holdOn)
            {
                meanwhile();
                if (release is null)
                {
                    inner.WaitForRawAsync(until, TimeSpan.FromSeconds(5)).ContinueWith(_ => { }).Wait();
                }
                else
                {
                    // TT4: only the test lets the page go, however slow the machine; the guard only ends a broken test.
                    release.Wait(TimeSpan.FromMinutes(1));
                }
            }
        }

        public void Replace(string sessionId) => inner.Replace(sessionId);

        public void ReplaceAgent(string sessionId, string agentId) => inner.ReplaceAgent(sessionId, agentId);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task A_page_holds_at_least_one_session(int count)
    {
        await using var follower = Follower();
        await follower.StartAsync();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => follower.LoadAsync(count, CancellationToken.None));
    }

    [Fact]
    public async Task An_old_file_that_changes_is_read_in_full()
    {
        var old = tree.ClaudeFile(ClaudeId);
        LogTree.Write(old, Line("old one") + "\n" + Line("old two") + "\n");
        LogTree.MakeOld(old);
        await using var follower = Follower();
        await follower.StartAsync();

        LogTree.Append(old, Line("new") + "\n");

        await sink.WaitForRawAsync(Line("new"));
        Assert.Equal([Line("old one"), Line("old two"), Line("new")], sink.Raws);
    }

    [Fact]
    public async Task An_unreadable_file_stops_only_itself_and_is_read_once_readable()
    {
        if (OperatingSystem.IsWindows())
        {
            return; // Unix file modes only.
        }

        var locked = tree.ClaudeFile(ClaudeId);
        var open = tree.CodexFile(CodexId);
        LogTree.Write(locked, Line("locked") + "\n");
        LogTree.Write(open, Line("open") + "\n");
        File.SetUnixFileMode(locked, UnixFileMode.None);
        try
        {
            await using var follower = Follower();
            await follower.StartAsync();
            await sink.WaitForRawAsync(Line("open"));

            LogTree.Append(open, Line("open later") + "\n");
            await sink.WaitForRawAsync(Line("open later"));
            Assert.DoesNotContain(Line("locked"), sink.Raws);

            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            await sink.WaitForRawAsync(Line("locked"));
        }
        finally
        {
            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    [Fact]
    public async Task A_deleted_file_does_not_stop_the_others()
    {
        var gone = tree.ClaudeFile(ClaudeId);
        var kept = tree.CodexFile(CodexId);
        LogTree.Write(gone, Line("gone") + "\n");
        LogTree.Write(kept, Line("kept") + "\n");
        await using var follower = Follower();
        await follower.StartAsync();
        await sink.WaitForRawAsync(Line("gone"));

        File.Delete(gone);
        LogTree.Append(kept, Line("kept later") + "\n");

        await sink.WaitForRawAsync(Line("kept later"));
    }

    [Fact]
    public void A_wait_for_an_event_that_does_arrive_allows_thirty_seconds() // TT5
    {
        Assert.Equal(TimeSpan.FromSeconds(30), RecordingSink.Patience);
    }

    [Fact]
    public async Task Missing_roots_are_fine_and_followed_once_they_appear()
    {
        var follower = new SessionLogFollower(
            new SessionLogFollowerOptions
            {
                ClaudeProjectsRoot = Path.Combine(tree.ClaudeRoot, "missing"),
                CodexSessionsRoot = Path.Combine(tree.CodexRoot, "missing"),
            },
            sink);
        await using (follower)
        {
            await follower.StartAsync();

            LogTree.Write(
                Path.Combine(tree.CodexRoot, "missing", "2026", "12", "03", $"rollout-2026-12-03T10-00-00-{CodexId}.jsonl"),
                Line("late root") + "\n");

            await sink.WaitForRawAsync(Line("late root"));
        }
    }

    [Fact]
    public async Task Nothing_arrives_after_the_follower_is_disposed()
    {
        var path = tree.CodexFile(CodexId);
        LogTree.Write(path, Line("before") + "\n");
        var follower = Follower();
        await follower.StartAsync();
        await sink.WaitForRawAsync(Line("before"));

        await follower.DisposeAsync();
        await follower.DisposeAsync(); // A second dispose does nothing.
        LogTree.Append(path, Line("after") + "\n");
        await Task.Delay(TimeSpan.FromSeconds(1));

        Assert.Equal([Line("before")], sink.Raws);
    }

    [Fact]
    public async Task Start_can_be_cancelled_and_refuses_a_second_call()
    {
        await using var follower = Follower();
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => follower.StartAsync(cancelled.Token));

        await using var other = Follower();
        await other.StartAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => other.StartAsync());
    }

    [Fact]
    public async Task A_replaced_file_at_least_as_long_rebuilds_its_session_without_mixing_the_files()
    {
        var path = tree.ClaudeFile(ClaudeId);
        var unfinished = Line("old unfinished");
        LogTree.Write(path, Line("old") + "\n" + unfinished[..12]);
        await using var follower = Follower();
        await follower.StartAsync();
        await sink.WaitForRawAsync(Line("old"));

        File.Delete(path);
        LogTree.Write(path, Line("new one, longer than before") + "\n" + Line("new two") + "\n");

        await sink.WaitForRawAsync(Line("new two"));
        Assert.Equal(
            [
                $"replace:{ClaudeId}",
                $"event:{ClaudeId}:{Line("old")}",
                $"replace:{ClaudeId}",
                $"event:{ClaudeId}:{Line("new one, longer than before")}",
                $"event:{ClaudeId}:{Line("new two")}",
            ],
            sink.Log);
    }

    [Fact]
    public async Task A_deleted_file_is_forgotten_and_read_from_the_start_when_it_returns()
    {
        var path = tree.CodexFile(CodexId);
        LogTree.Write(path, Line("first life") + "\n");
        await using var follower = Follower();
        await follower.StartAsync();
        await sink.WaitForRawAsync(Line("first life"));

        File.Delete(path);
        await Task.Delay(TimeSpan.FromSeconds(1.5)); // Three polls see it gone.
        LogTree.Write(path, Line("first life") + "\n");

        // The second read delivers its replace and then its event, so wait for that event, not only the replace.
        await sink.WaitForAsync(log => log.Count(entry => entry == $"event:{CodexId}:{Line("first life")}") == 2);
        Assert.Equal(
            [
                $"replace:{CodexId}",
                $"event:{CodexId}:{Line("first life")}",
                $"replace:{CodexId}",
                $"event:{CodexId}:{Line("first life")}",
            ],
            sink.Log);
    }

    [Fact]
    public async Task A_deleted_file_that_returns_empty_clears_its_session_once()
    {
        var path = tree.CodexFile(CodexId);
        LogTree.Write(path, Line("first life") + "\n");
        await using var follower = Follower();
        await follower.StartAsync();
        await sink.WaitForRawAsync(Line("first life"));
        File.Delete(path);
        await Task.Delay(TimeSpan.FromSeconds(1.5)); // Three polls see it gone.

        LogTree.Write(path, "");
        await sink.WaitForAsync(log => log.Count(entry => entry == $"replace:{CodexId}") == 2);
        LogTree.Append(path, Line("second life") + "\n");

        await sink.WaitForRawAsync(Line("second life"));
        Assert.Equal(
            [
                $"replace:{CodexId}",
                $"event:{CodexId}:{Line("first life")}",
                $"replace:{CodexId}",
                $"event:{CodexId}:{Line("second life")}",
            ],
            sink.Log);
    }

    [Fact]
    public async Task An_old_file_in_a_folder_that_appears_after_start_waits_until_it_changes()
    {
        await using var follower = Follower();
        await follower.StartAsync();
        var trigger = tree.CodexFile(CodexId);
        var old = tree.ClaudeFile(ClaudeId, project: "-Users-example-restored");
        tree.WriteOld(old, Line("restored old") + "\n"); // Never seen as recent, even for a moment.
        await Task.Delay(TimeSpan.FromSeconds(1.5));
        LogTree.Write(trigger, Line("trigger") + "\n");
        await sink.WaitForRawAsync(Line("trigger"));
        Assert.DoesNotContain(Line("restored old"), sink.Raws);

        LogTree.Append(old, Line("restored new") + "\n");

        await sink.WaitForRawAsync(Line("restored new"));
        Assert.Equal([Line("restored old"), Line("restored new")], sink.Raws.Where(raw => raw.Contains("restored")));
    }

    [Fact]
    public async Task The_window_for_files_first_seen_later_moves_with_time()
    {
        var window = TimeSpan.FromSeconds(2);
        var startedAt = DateTime.UtcNow;
        await using var follower = Follower(startupWindow: window);
        await follower.StartAsync();
        await Task.Delay(window + TimeSpan.FromSeconds(1.5));
        var trigger = tree.CodexFile(CodexId);
        var late = tree.ClaudeFile(ClaudeId, project: "-Users-example-restored");
        // Newer than start - window, older than now - window; dated before it appears, so no poll sees it as new.
        tree.WriteOld(late, Line("inside the start-up window only") + "\n", startedAt);

        LogTree.Write(trigger, Line("trigger") + "\n");

        await sink.WaitForRawAsync(Line("trigger"));
        await Task.Delay(TimeSpan.FromSeconds(1));
        Assert.DoesNotContain(Line("inside the start-up window only"), sink.Raws);
    }

    [Fact]
    public async Task A_cancellation_error_from_the_sink_or_fault_callback_stops_only_that_file()
    {
        var failing = tree.ClaudeFile(ClaudeId);
        var healthy = tree.CodexFile(CodexId);
        LogTree.Write(failing, Line("boom") + "\n");
        LogTree.Write(healthy, Line("healthy") + "\n");
        await using var follower = Follower(
            new FailingSink(sink, ClaudeId, _ => new OperationCanceledException("sink's own token")),
            _ => throw new OperationCanceledException("callback's own token"));
        await follower.StartAsync();
        await sink.WaitForRawAsync(Line("healthy"));

        LogTree.Append(healthy, Line("healthy later") + "\n");

        await sink.WaitForRawAsync(Line("healthy later"));
    }

    [Fact]
    public async Task A_start_cancelled_before_it_began_can_be_retried()
    {
        LogTree.Write(tree.CodexFile(CodexId), Line("codex") + "\n");
        await using var follower = Follower();
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => follower.StartAsync(cancelled.Token));

        await follower.StartAsync();

        await sink.WaitForRawAsync(Line("codex"));
    }

    [Fact]
    public async Task A_start_cancelled_while_reading_can_be_retried()
    {
        LogTree.Write(tree.CodexFile(CodexId), Line("codex") + "\n");
        using var cancelled = new CancellationTokenSource();
        await using var follower = Follower(new CallbackSink(sink, cancelled.Cancel));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => follower.StartAsync(cancelled.Token));

        await follower.StartAsync();
        LogTree.Write(tree.ClaudeFile(ClaudeId), Line("after retry") + "\n");

        await sink.WaitForRawAsync(Line("after retry"));
    }

    [Fact]
    public async Task A_start_cancelled_in_the_middle_of_a_file_reads_the_rest_on_retry()
    {
        var lines = Enumerable.Range(0, 2000).Select(i => Line($"line {i:D4} {new string('x', 80)}")).ToList();
        LogTree.Write(tree.CodexFile(CodexId), string.Join("\n", lines) + "\n"); // Several 64 KB chunks.
        using var cancelled = new CancellationTokenSource();
        await using var follower = Follower(new CallbackSink(sink, cancelled.Cancel));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => follower.StartAsync(cancelled.Token));

        await follower.StartAsync();

        await sink.WaitForRawAsync(lines[^1]);
        Assert.Equal(lines, sink.Raws);
    }

    [Fact]
    public async Task An_io_error_from_the_sink_when_replacing_is_a_fault()
    {
        var faults = new List<SessionLogFault>();
        LogTree.Write(tree.ClaudeFile(ClaudeId), Line("boom") + "\n");
        await using var follower = Follower(new ReplaceFailingSink(), fault => { lock (faults) { faults.Add(fault); } });

        await follower.StartAsync();

        lock (faults)
        {
            Assert.Equal(nameof(IOException), Assert.Single(faults).ExceptionType);
        }
    }

    [Fact]
    public async Task An_io_error_from_the_sink_is_a_fault_not_an_unreadable_file()
    {
        var faults = new List<SessionLogFault>();
        var failing = tree.ClaudeFile(ClaudeId);
        LogTree.Write(failing, Line("boom") + "\n");
        await using var follower = Follower(
            new FailingSink(sink, ClaudeId, raw => new IOException($"disk full: {raw}")),
            fault => { lock (faults) { faults.Add(fault); } });

        await follower.StartAsync();

        lock (faults)
        {
            var fault = Assert.Single(faults);
            Assert.Equal(nameof(IOException), fault.ExceptionType);
        }
    }

    [Fact]
    public async Task A_fault_while_delivering_stops_only_that_file_and_is_reported_without_content()
    {
        var faults = new List<SessionLogFault>();
        var failing = tree.ClaudeFile(ClaudeId);
        var healthy = tree.CodexFile(CodexId);
        LogTree.Write(failing, Line("boom") + "\n");
        LogTree.Write(healthy, Line("healthy") + "\n");
        await using var follower = Follower(new FailingSink(sink, ClaudeId), fault => { lock (faults) { faults.Add(fault); } });
        await follower.StartAsync();
        await sink.WaitForRawAsync(Line("healthy"));

        LogTree.Append(failing, Line("boom again") + "\n");
        LogTree.Append(healthy, Line("healthy later") + "\n");

        await sink.WaitForRawAsync(Line("healthy later"));
        await Task.Delay(TimeSpan.FromSeconds(1));
        lock (faults)
        {
            var fault = Assert.Single(faults);
            Assert.Equal(Path.GetFullPath(failing), fault.Path);
            Assert.Equal(nameof(InvalidOperationException), fault.ExceptionType);
            Assert.DoesNotContain("boom", fault.ToString());
        }
    }

    [Fact]
    public async Task A_fault_callback_that_throws_does_not_stop_the_other_files()
    {
        var failing = tree.ClaudeFile(ClaudeId);
        var healthy = tree.CodexFile(CodexId);
        LogTree.Write(failing, Line("boom") + "\n");
        LogTree.Write(healthy, Line("healthy") + "\n");
        await using var follower = Follower(
            new FailingSink(sink, ClaudeId), _ => throw new InvalidOperationException("callback bug"));
        await follower.StartAsync();
        await sink.WaitForRawAsync(Line("healthy"));

        LogTree.Append(healthy, Line("healthy later") + "\n");

        await sink.WaitForRawAsync(Line("healthy later"));
    }

    [Fact]
    public async Task A_line_longer_than_the_limit_is_kept_as_an_unrecognised_line_without_its_content()
    {
        var path = tree.CodexFile(CodexId);
        var huge = Line(new string('x', 100));
        LogTree.Write(path, Line("before") + "\n" + huge[..60]);
        await using var follower = Follower(maxLineBytes: 64);
        await follower.StartAsync();
        await sink.WaitForRawAsync(Line("before"));

        LogTree.Append(path, huge[60..] + "\n" + Line("after") + "\n");

        await sink.WaitForRawAsync(Line("after"));
        var events = sink.Events;
        Assert.Equal(3, events.Count);
        Assert.Equal("", events[1].Raw);
        Assert.Equal(new UnrecognisedLine("line too long"), events[1].Payload);
    }

    [Fact]
    public async Task Start_and_dispose_at_the_same_time_never_fail_with_another_error()
    {
        LogTree.Write(tree.CodexFile(CodexId), Line("one") + "\n");
        for (var attempt = 0; attempt < 100; attempt++)
        {
            var follower = Follower(new RecordingSink());
            var start = Task.Run(() => follower.StartAsync());
            await Task.Delay(attempt % 5);
            await follower.DisposeAsync();
            try
            {
                await start;
            }
            catch (OperationCanceledException)
            {
                // Dispose won the race during start-up.
            }
            catch (ObjectDisposedException ex) when (ex.ObjectName == typeof(SessionLogFollower).FullName)
            {
                // Dispose won the race before start-up began.
            }
        }
    }

    /// <summary>Throws for one session, as a faulty sink or reader would.</summary>
    private sealed class ReplaceFailingSink : ISessionEventSink
    {
        public void Receive(SessionEvent sessionEvent)
        {
        }

        public void Replace(string sessionId) => throw new IOException("store unavailable");

        public void ReplaceAgent(string sessionId, string agentId) => throw new IOException("store unavailable");
    }

    private sealed class CallbackSink(RecordingSink inner, Action onReceive) : ISessionEventSink
    {
        public void Receive(SessionEvent sessionEvent)
        {
            inner.Receive(sessionEvent);
            onReceive();
        }

        public void Replace(string sessionId) => inner.Replace(sessionId);

        public void ReplaceAgent(string sessionId, string agentId) => inner.ReplaceAgent(sessionId, agentId);
    }

    private sealed class FailingSink(RecordingSink inner, string failFor, Func<string, Exception>? error = null) : ISessionEventSink
    {
        public void Receive(SessionEvent sessionEvent)
        {
            if (sessionEvent.SessionId == failFor)
            {
                throw error?.Invoke(sessionEvent.Raw) ?? new InvalidOperationException($"boom: {sessionEvent.Raw}");
            }

            inner.Receive(sessionEvent);
        }

        public void Replace(string sessionId) => inner.Replace(sessionId);

        public void ReplaceAgent(string sessionId, string agentId) => inner.ReplaceAgent(sessionId, agentId);
    }

    [Fact]
    public void Options_default_to_the_home_folders_and_refuse_bad_values()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var defaults = new SessionLogFollowerOptions();

        Assert.Equal(Path.Combine(home, ".claude", "projects"), defaults.ClaudeProjectsRoot);
        Assert.Equal(Path.Combine(home, ".codex", "sessions"), defaults.CodexSessionsRoot);
        Assert.Equal(TimeSpan.FromMilliseconds(500), defaults.PollInterval);
        Assert.Equal(TimeSpan.FromHours(24), defaults.StartupWindow);
        Assert.Equal(64L * 1024 * 1024, defaults.MaxLineBytes);
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new SessionLogFollower(defaults with { MaxLineBytes = 0 }, sink));
        Assert.Throws<ArgumentNullException>(() => new SessionLogFollower(null!, sink));
        Assert.Throws<ArgumentNullException>(() => new SessionLogFollower(defaults, null!));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new SessionLogFollower(defaults with { PollInterval = TimeSpan.Zero }, sink));
        Assert.Throws<ArgumentException>(() => new SessionLogFollower(defaults with { ClaudeProjectsRoot = " " }, sink));
    }
}
