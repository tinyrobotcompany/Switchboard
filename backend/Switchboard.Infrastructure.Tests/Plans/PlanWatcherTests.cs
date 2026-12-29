using System.Diagnostics;
using Switchboard.Application.Plans;
using Switchboard.Infrastructure.Plans;

namespace Switchboard.Infrastructure.Tests.Plans;

/// <summary>
/// #168, PIX-08: the plans are read at start, and a change to a plan file reaches the catalog within 1 second. A file
/// that can no longer be read keeps the plan's last good state, marked unreadable, and never stops the watcher.
/// </summary>
[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
public sealed class PlanWatcherTests : IDisposable
{
    private static readonly TimeSpan Freshness = TimeSpan.FromSeconds(1);

    private readonly PlanStateFolder state = new();
    private readonly PlanCatalog catalog = new();
    private readonly List<PlanRefusal> refusals = [];

    public void Dispose() => state.Dispose();

    [Fact]
    public async Task The_plans_are_in_the_catalog_once_started()
    {
        state.AddFixture("good/plant-care-a2");
        state.AddFixture("good/switchboard-build");
        Directory.CreateDirectory(Path.Combine(state.Plans, "never-good"));
        File.Copy(PlanStateFolder.Fixture("bad/plan-extra-field.json"), state.PlanFile("never-good"));

        await using var watcher = await StartAsync();

        Assert.Equal(["plant-care", "switchboard-plan"], catalog.All().Select(entry => entry.Id));
        Assert.All(catalog.All(), entry => Assert.Equal("standard", entry.Workflow?.Name));
    }

    [Fact]
    [Trait("Category", "Performance")] // TT1: CI only.
    public async Task A_rewritten_plan_file_reaches_the_catalog_within_a_second()
    {
        var id = state.AddFixture("good/plant-care-s3");
        await using var watcher = await StartAsync();
        var plan = state.ReadPlan(id);
        plan["revision"] = 8;
        var seen = catalog.Version;

        var clock = Stopwatch.StartNew();
        state.WritePlan(id, plan);
        await WaitForAsync(() => catalog.Find(id)?.Plan.GetProperty("revision").GetInt32() == 8, seen);

        Assert.True(clock.Elapsed < Freshness, $"took {clock.Elapsed}");
    }

    [Fact]
    public async Task A_plan_that_becomes_unreadable_keeps_its_last_good_state_and_recovers()
    {
        var id = state.AddFixture("good/plant-care-s3");
        await using var watcher = await StartAsync();
        var good = state.ReadPlan(id);

        state.WritePlan(id, "{ broken");
        await WaitForAsync(() => catalog.Find(id)?.Unreadable == true, 0);

        Assert.Equal(7, catalog.Find(id)!.Plan.GetProperty("revision").GetInt32());
        Assert.Contains(new PlanRefusal(id, "not valid JSON"), refusals);

        good["revision"] = 9;
        state.WritePlan(id, good);
        await WaitForAsync(() => catalog.Find(id) is { Unreadable: false } entry && entry.Plan.GetProperty("revision").GetInt32() == 9, 0);
    }

    [Fact]
    public async Task A_plan_that_appears_later_is_added_and_one_removed_is_dropped()
    {
        await using var watcher = await StartAsync();

        var id = state.AddFixture("good/switchboard-build");
        await WaitForAsync(() => catalog.Find(id) is not null, 0);

        Directory.Delete(Path.Combine(state.Plans, id), recursive: true);
        await WaitForAsync(() => catalog.Find(id) is null, 0);
    }

    [Fact]
    public async Task A_workflow_copy_written_later_is_picked_up()
    {
        var id = state.AddFixture("good/plant-care-s3");
        File.Delete(Path.Combine(state.Workflows, "standard-1.json"));
        await using var watcher = await StartAsync();
        Assert.Null(catalog.Find(id)!.Workflow);

        state.AddWorkflow();

        await WaitForAsync(() => catalog.Find(id)?.Workflow is not null, 0);
    }

    [Fact]
    public async Task A_new_output_file_is_picked_up_without_a_change_to_the_plan_file()
    {
        var id = state.AddFixture("good/plant-care-a2");
        File.Delete(Path.Combine(state.Plans, id, "prd.md"));
        await using var watcher = await StartAsync();
        Assert.Null(catalog.Find(id)); // Its output is missing: refused, never read well.

        File.WriteAllText(Path.Combine(state.Plans, id, "prd.md"), "# PRD");

        await WaitForAsync(() => catalog.Find(id) is not null, 0);
    }

    [Fact]
    public async Task A_file_it_may_not_open_is_refused_and_the_watcher_goes_on()
    {
        var id = state.AddFixture("good/plant-care-s3");
        var other = state.AddFixture("good/switchboard-build");
        await using var watcher = await StartAsync();

        File.SetUnixFileMode(state.PlanFile(id), UnixFileMode.None);
        File.SetLastWriteTimeUtc(state.PlanFile(id), DateTime.UtcNow.AddMinutes(1));
        await WaitForAsync(() => catalog.Find(id)?.Unreadable == true, 0);

        var plan = state.ReadPlan(other);
        plan["revision"] = 42;
        state.WritePlan(other, plan);
        await WaitForAsync(() => catalog.Find(other)?.Plan.GetProperty("revision").GetInt32() == 42, 0);
        File.SetUnixFileMode(state.PlanFile(id), UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }

    [Fact]
    public async Task A_plan_folder_it_may_not_list_is_refused_once_not_on_every_poll()
    {
        var id = state.AddFixture("good/plant-care-s3");
        await using var watcher = await StartAsync();
        var folder = Path.Combine(state.Plans, id);

        File.SetUnixFileMode(folder, UnixFileMode.None);
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(800)); // 8 polls.
            lock (refusals)
            {
                // Each reason once (a read under way when the mode changed may give its own), never once per poll.
                var reasons = refusals.Where(refusal => refusal.Id == id).Select(refusal => refusal.Reason).ToList();
                Assert.InRange(reasons.Count, 1, 2);
                Assert.Equal(reasons.Count, reasons.Distinct().Count());
            }
        }
        finally
        {
            File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public async Task A_refusal_callback_that_throws_never_stops_the_watcher()
    {
        var id = state.AddFixture("good/plant-care-s3");
        var other = state.AddFixture("good/switchboard-build");
        state.WritePlan(id, "not json");
        await using var watcher = new PlanWatcher(
            new PlanWatcherOptions { StateDirectory = state.Root, PollInterval = TimeSpan.FromMilliseconds(100) },
            catalog,
            _ => throw new InvalidOperationException("logger gone"));
        await watcher.StartAsync();

        var plan = state.ReadPlan(other);
        plan["revision"] = 42;
        state.WritePlan(other, plan);
        await WaitForAsync(() => catalog.Find(other)?.Plan.GetProperty("revision").GetInt32() == 42, 0);
    }

    [Fact]
    public async Task A_plan_file_made_readable_again_by_chmod_alone_is_read_again()
    {
        var id = state.AddFixture("good/plant-care-s3");
        var file = state.PlanFile(id);
        var written = File.GetLastWriteTimeUtc(file);
        File.SetUnixFileMode(file, UnixFileMode.None);
        await using var watcher = await StartAsync();
        await WaitForAsync(() => refusals.Exists(refusal => refusal.Id == id), 0);
        Assert.Null(catalog.Find(id));

        File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        Assert.Equal(written, File.GetLastWriteTimeUtc(file)); // Nothing but the mode changed.

        await WaitForAsync(() => catalog.Find(id) is { Unreadable: false }, 0);
    }

    [Fact]
    public async Task A_second_write_with_the_same_length_and_time_is_still_read_when_it_comes_soon_after()
    {
        var id = state.AddFixture("good/plant-care-s3");
        await using var watcher = await StartAsync();
        var file = state.PlanFile(id);
        var plan = state.ReadPlan(id);
        plan["revision"] = 41;
        state.WritePlan(id, plan);
        var coarse = File.GetLastWriteTimeUtc(file);
        await WaitForAsync(() => catalog.Find(id)?.Plan.GetProperty("revision").GetInt32() == 41, 0);

        plan["revision"] = 42; // Same length, and the same time as a coarse file clock would give it.
        state.WritePlan(id, plan);
        File.SetLastWriteTimeUtc(file, coarse);

        await WaitForAsync(() => catalog.Find(id)?.Plan.GetProperty("revision").GetInt32() == 42, 0);
    }

    [Fact]
    public async Task A_read_that_never_ends_is_given_up_and_the_other_plans_go_on()
    {
        var stuck = state.AddFixture("good/plant-care-s3");
        var other = state.AddFixture("good/switchboard-build");
        var real = new PlanFolder(state.Root);
        using var never = new ManualResetEventSlim();
        await using var watcher = new PlanWatcher(
            new PlanWatcherOptions { StateDirectory = state.Root, PollInterval = TimeSpan.FromMilliseconds(100), ReadTimeout = TimeSpan.FromMilliseconds(200) },
            catalog,
            refusal => { lock (refusals) refusals.Add(refusal); },
            id =>
            {
                if (id == stuck) never.Wait(TimeSpan.FromSeconds(30)); // As an open on a FIFO swapped in would block.
                return real.Read(id);
            });
        try
        {
            await watcher.StartAsync();

            Assert.NotNull(catalog.Find(other));
            await UntilAsync(() => { lock (refusals) return refusals.Contains(new PlanRefusal(stuck, "took too long to read")); });
        }
        finally
        {
            never.Set();
        }
    }

    [Fact]
    public async Task A_plan_refused_for_the_same_reason_on_every_read_is_reported_once()
    {
        var id = state.AddFixture("good/plant-care-s3");
        state.WritePlan(id, "not json"); // Written just now: re-read on every poll while its stamp settles.
        await using var watcher = await StartAsync();

        await Task.Delay(TimeSpan.FromMilliseconds(800));

        lock (refusals) Assert.Single(refusals, refusal => refusal.Id == id);
    }

    [Fact]
    public async Task Plans_past_the_limit_are_refused_once_and_never_read()
    {
        var ids = Enumerable.Range(0, 3).Select(i => state.AddFixture("good/plant-care-s3", $"plan-{i}")).ToList();
        var read = new System.Collections.Concurrent.ConcurrentBag<string>();
        await using var watcher = new PlanWatcher(
            new PlanWatcherOptions { StateDirectory = state.Root, PollInterval = TimeSpan.FromMilliseconds(50), MaxPlans = 2 },
            catalog,
            refusal => { lock (refusals) refusals.Add(refusal); },
            read: id => { read.Add(id); return new PlanRead.Missing(); });
        await watcher.StartAsync();
        await Task.Delay(TimeSpan.FromMilliseconds(300)); // Several polls.

        Assert.DoesNotContain("plan-2", read); // Ids in order: the third is past the limit.
        lock (refusals) Assert.Single(refusals, refusal => refusal == new PlanRefusal("plan-2", "too many plans"));
    }

    [Fact]
    public async Task A_plan_back_inside_the_limit_is_read_again()
    {
        AddPlan("plan-b");
        AddPlan("plan-c");
        await using var watcher = new PlanWatcher(
            new PlanWatcherOptions { StateDirectory = state.Root, PollInterval = TimeSpan.FromMilliseconds(50), MaxPlans = 2 },
            catalog);
        await watcher.StartAsync();
        Assert.False(catalog.Find("plan-c")!.Unreadable);
        await Task.Delay(TimeSpan.FromSeconds(2.5)); // Past the 2 s settle after a plan is first seen: no read is due.

        AddCopy("plan-b", "plan-a"); // Pushes plan-c past the limit.
        await UntilAsync(() => catalog.Find("plan-c")!.Unreadable);
        Directory.Delete(Path.Combine(state.Root, "plans", "plan-a"), recursive: true);

        await UntilAsync(() => !catalog.Find("plan-c")!.Unreadable);
    }

    [Fact]
    public async Task A_read_that_ends_after_its_plan_went_past_the_limit_changes_nothing()
    {
        AddPlan("plan-b");
        AddPlan("plan-c");
        using var holdC = new ManualResetEventSlim(initialState: true);
        var cReading = new ManualResetEventSlim();
        await using var watcher = new PlanWatcher(
            new PlanWatcherOptions { StateDirectory = state.Root, PollInterval = TimeSpan.FromMilliseconds(50), MaxPlans = 2, ReadTimeout = TimeSpan.FromSeconds(10) },
            catalog,
            refusal => { lock (refusals) refusals.Add(refusal); },
            read: id =>
            {
                if (id == "plan-c" && !holdC.IsSet)
                {
                    cReading.Set();
                    holdC.Wait(TimeSpan.FromSeconds(30));
                }

                return new PlanFolder(state.Root).Read(id);
            });
        try
        {
            await watcher.StartAsync();
            await Task.Delay(TimeSpan.FromSeconds(2.5)); // Past the settle: plan-c is read only when it changes.
            holdC.Reset();
            var c = state.ReadPlan("plan-c");
            c["revision"] = 7;
            state.WritePlan("plan-c", c);
            Assert.True(cReading.Wait(TimeSpan.FromSeconds(30)));

            AddCopy("plan-b", "plan-a"); // Pushes plan-c past the limit while it is being read.
            await UntilAsync(() => { lock (refusals) return refusals.Contains(new PlanRefusal("plan-c", "too many plans")); });
            holdC.Set();
            await Task.Delay(TimeSpan.FromMilliseconds(300)); // The read ends; several polls.

            Assert.True(catalog.Find("plan-c")!.Unreadable);
            lock (refusals) Assert.Single(refusals, refusal => refusal.Id == "plan-c");
        }
        finally
        {
            holdC.Set();
        }
    }

    [Fact]
    public async Task A_watcher_stopped_while_it_starts_never_starts_watching()
    {
        AddPlan("slow");
        using var release = new ManualResetEventSlim();
        var read = new System.Collections.Concurrent.ConcurrentBag<string>();
        var watcher = new PlanWatcher(
            new PlanWatcherOptions { StateDirectory = state.Root, PollInterval = TimeSpan.FromMilliseconds(50), StartBudget = TimeSpan.FromMilliseconds(500) },
            catalog,
            read: id => { read.Add(id); release.Wait(TimeSpan.FromSeconds(30)); return new PlanRead.Missing(); });
        try
        {
            var starting = watcher.StartAsync();
            await UntilAsync(() => read.Contains("slow"));
            await watcher.DisposeAsync();
            AddCopy("slow", "after");
            await starting;
            await Task.Delay(TimeSpan.FromMilliseconds(300)); // Several polls, were it watching.

            Assert.DoesNotContain("after", read);
        }
        finally
        {
            release.Set();
        }
    }

    [Fact]
    public async Task A_plan_past_the_limit_that_is_deleted_leaves_the_catalog()
    {
        AddPlan("plan-b");
        AddPlan("plan-c");
        await using var watcher = new PlanWatcher(
            new PlanWatcherOptions { StateDirectory = state.Root, PollInterval = TimeSpan.FromMilliseconds(50), MaxPlans = 2 },
            catalog);
        await watcher.StartAsync();
        AddCopy("plan-b", "plan-a"); // Pushes plan-c past the limit.
        await UntilAsync(() => catalog.Find("plan-c")!.Unreadable);

        Directory.Delete(Path.Combine(state.Root, "plans", "plan-c"), recursive: true);

        await UntilAsync(() => catalog.Find("plan-c") is null);
    }

    [Fact]
    public async Task Each_reason_is_reported_once_even_when_reasons_alternate()
    {
        AddPlan("flip");
        var reads = 0;
        await using var watcher = new PlanWatcher(
            new PlanWatcherOptions { StateDirectory = state.Root, PollInterval = TimeSpan.FromMilliseconds(50) },
            catalog,
            refusal => { lock (refusals) refusals.Add(refusal); },
            read: _ => new PlanRead.Refused(Interlocked.Increment(ref reads) % 2 == 1 ? "first" : "second"));
        await watcher.StartAsync();
        await UntilAsync(() => Volatile.Read(ref reads) >= 5); // Retried every second while refused.

        lock (refusals)
        {
            Assert.Single(refusals, refusal => refusal.Reason == "first");
            Assert.Single(refusals, refusal => refusal.Reason == "second");
        }
    }

    [Fact]
    public async Task A_read_that_cannot_be_started_refuses_its_plan_and_the_watcher_goes_on()
    {
        AddPlan("plan-a");
        AddPlan("plan-b");
        var fail = 1;
        await using var watcher = new PlanWatcher(
            new PlanWatcherOptions
            {
                StateDirectory = state.Root,
                PollInterval = TimeSpan.FromMilliseconds(50),
                MaxPlans = 1, // One read at a time: a count left behind by the failed start would block every other.
                StartRead = body => Interlocked.Exchange(ref fail, 0) == 1
                    ? throw new OutOfMemoryException("no thread")
                    : Task.Factory.StartNew(body, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default),
            },
            catalog,
            refusal => { lock (refusals) refusals.Add(refusal); });
        await watcher.StartAsync();

        lock (refusals) Assert.Contains(new PlanRefusal("plan-a", "could not be read"), refusals);
        await UntilAsync(() => catalog.Find("plan-a") is { Unreadable: false });
    }

    [Fact]
    public async Task A_start_cancelled_leaves_the_catalog_alone()
    {
        AddPlan("slow");
        using var release = new ManualResetEventSlim();
        using var cancel = new CancellationTokenSource();
        var watcher = new PlanWatcher(
            new PlanWatcherOptions { StateDirectory = state.Root, PollInterval = TimeSpan.FromMilliseconds(50) },
            catalog,
            read: id => { release.Wait(TimeSpan.FromSeconds(30)); return new PlanFolder(state.Root).Read(id); });
        try
        {
            var starting = watcher.StartAsync(cancel.Token);
            await cancel.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => starting);
            release.Set();
            await Task.Delay(TimeSpan.FromMilliseconds(300)); // The read ends.

            Assert.Null(catalog.Find("slow"));
        }
        finally
        {
            release.Set();
            await watcher.DisposeAsync();
        }
    }

    [Fact]
    public async Task Stalled_reads_of_plans_that_are_gone_still_count_against_the_limit()
    {
        using var release = new ManualResetEventSlim();
        var started = new System.Collections.Concurrent.ConcurrentBag<string>();
        await using var watcher = new PlanWatcher(
            new PlanWatcherOptions { StateDirectory = state.Root, PollInterval = TimeSpan.FromMilliseconds(50), MaxPlans = 2, StartBudget = TimeSpan.FromMilliseconds(100) },
            catalog,
            read: id => { started.Add(id); release.Wait(TimeSpan.FromSeconds(30)); return new PlanRead.Missing(); });
        try
        {
            state.AddFixture("good/plant-care-s3", "stall-1");
            state.AddFixture("good/plant-care-s3", "stall-2");
            await watcher.StartAsync();
            await UntilAsync(() => started.Count == 2);
            Directory.Delete(Path.Combine(state.Root, "plans", "stall-1"), recursive: true);
            Directory.Delete(Path.Combine(state.Root, "plans", "stall-2"), recursive: true);
            state.AddFixture("good/plant-care-s3", "fresh");
            await Task.Delay(TimeSpan.FromMilliseconds(300)); // Several polls.

            Assert.DoesNotContain("fresh", started); // Two reads still hold their threads: no third starts.
            release.Set();
            await UntilAsync(() => started.Contains("fresh"));
        }
        finally
        {
            release.Set();
        }
    }

    [Fact]
    public async Task Reads_never_hold_a_thread_pool_thread()
    {
        state.AddFixture("good/plant-care-s3");
        var onPool = new System.Collections.Concurrent.ConcurrentBag<bool>();
        await using var watcher = new PlanWatcher(
            new PlanWatcherOptions { StateDirectory = state.Root, PollInterval = TimeSpan.FromMilliseconds(50) },
            catalog,
            read: _ => { onPool.Add(Thread.CurrentThread.IsThreadPoolThread); return new PlanRead.Missing(); });
        await watcher.StartAsync();

        Assert.NotEmpty(onPool);
        Assert.DoesNotContain(true, onPool); // A read that never ends strands its own thread, never one the server needs.
    }

    [Fact]
    [Trait("Category", "Performance")] // TT1: CI only.
    public async Task Many_stalled_plans_hold_up_neither_the_start_nor_the_stop()
    {
        var ids = Enumerable.Range(0, 4).Select(i => state.AddFixture("good/plant-care-s3", $"stalled-{i}")).ToList();
        using var never = new ManualResetEventSlim();
        var watcher = new PlanWatcher(
            new PlanWatcherOptions
            {
                StateDirectory = state.Root,
                PollInterval = TimeSpan.FromMilliseconds(100),
                ReadTimeout = TimeSpan.FromMilliseconds(400),
                StartBudget = TimeSpan.FromMilliseconds(500),
            },
            catalog,
            read: _ => { never.Wait(TimeSpan.FromSeconds(30)); return new PlanRead.Missing(); });

        try
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            await watcher.StartAsync();
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(1.5), $"start took {clock.Elapsed}"); // Not 4 × 400 ms.

            await Task.Delay(TimeSpan.FromMilliseconds(300)); // Reads are under way.
            clock.Restart();
            await watcher.DisposeAsync();
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(1.5), $"stop took {clock.Elapsed}");
        }
        finally
        {
            never.Set(); // Releases the blocked readers even when an assertion fails.
            await watcher.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_plan_whose_read_once_ran_too_long_is_read_again_without_any_change_to_its_files()
    {
        var id = state.AddFixture("good/plant-care-s3");
        var real = new PlanFolder(state.Root);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await using var watcher = new PlanWatcher(
            new PlanWatcherOptions { StateDirectory = state.Root, PollInterval = TimeSpan.FromMilliseconds(100), ReadTimeout = TimeSpan.FromMilliseconds(200), StartBudget = TimeSpan.FromMilliseconds(300) },
            catalog,
            refusal => { lock (refusals) refusals.Add(refusal); },
            read: plan =>
            {
                if (clock.Elapsed < TimeSpan.FromSeconds(3))
                {
                    return new PlanRead.Refused("could not be opened"); // A passing cause, outlasting the settle time.
                }

                return real.Read(plan);
            });
        await watcher.StartAsync();
        lock (refusals) Assert.Contains(new PlanRefusal(id, "could not be opened"), refusals);

        // Nothing in the folder changes: the plan is read again once the cause has passed.
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (catalog.Find(id) is null)
        {
            await Task.Delay(50, limit.Token);
        }
    }

    [Fact]
    [Trait("Category", "Performance")] // TT1: CI only.
    public async Task A_plan_whose_read_never_ends_delays_no_change_to_another_plan()
    {
        var stuck = state.AddFixture("good/plant-care-s3");
        var other = state.AddFixture("good/switchboard-build");
        var real = new PlanFolder(state.Root);
        using var never = new ManualResetEventSlim();
        await using var watcher = new PlanWatcher(
            new PlanWatcherOptions { StateDirectory = state.Root, PollInterval = TimeSpan.FromMilliseconds(100), ReadTimeout = TimeSpan.FromSeconds(2), StartBudget = TimeSpan.FromMilliseconds(300) },
            catalog,
            read: id =>
            {
                if (id == stuck) never.Wait(TimeSpan.FromSeconds(30));
                return real.Read(id);
            });
        await watcher.StartAsync();
        using var touching = new CancellationTokenSource();
        var toucher = Task.Run(async () =>
        {
            while (!touching.IsCancellationRequested)
            {
                File.SetLastWriteTimeUtc(state.PlanFile(stuck), DateTime.UtcNow); // Keeps changing, so it is read again.
                await Task.Delay(100);
            }
        });
        await Task.Delay(TimeSpan.FromMilliseconds(500));

        var plan = state.ReadPlan(other);
        plan["revision"] = 42;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        state.WritePlan(other, plan);
        await WaitForAsync(() => catalog.Find(other)?.Plan.GetProperty("revision").GetInt32() == 42, 0);

        try
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(1), $"took {clock.Elapsed}");
        }
        finally
        {
            await touching.CancelAsync();
            await toucher;
            never.Set();
        }
    }

    [Fact]
    public async Task A_read_that_ran_past_its_timeout_still_counts_when_it_ends_and_the_plan_is_read_again()
    {
        var id = state.AddFixture("good/plant-care-s3");
        var real = new PlanFolder(state.Root);
        using var slow = new ManualResetEventSlim();
        var first = 1;
        await using var watcher = new PlanWatcher(
            new PlanWatcherOptions { StateDirectory = state.Root, PollInterval = TimeSpan.FromMilliseconds(100), ReadTimeout = TimeSpan.FromMilliseconds(300), StartBudget = TimeSpan.FromMilliseconds(400) },
            catalog,
            refusal => { lock (refusals) refusals.Add(refusal); },
            plan =>
            {
                if (Interlocked.Exchange(ref first, 0) == 1) slow.Wait(TimeSpan.FromSeconds(30)); // A slow disk.
                return real.Read(plan);
            });
        try
        {
            await watcher.StartAsync();
            await UntilAsync(() => { lock (refusals) return refusals.Contains(new PlanRefusal(id, "took too long to read")); });

            var put = state.ReadPlan(id);
            put["revision"] = 99;
            state.WritePlan(id, put); // Changed while the slow read runs.
            slow.Set();

            await UntilAsync(() => catalog.Find(id)?.Plan.GetProperty("revision").GetInt32() == 99);
        }
        finally
        {
            slow.Set();
        }
    }

    [Fact]
    public async Task Disposing_twice_at_once_is_harmless()
    {
        var watcher = await StartAsync();

        await Task.WhenAll(watcher.DisposeAsync().AsTask(), watcher.DisposeAsync().AsTask(), Task.Run(() => watcher.DisposeAsync().AsTask()));
        await watcher.DisposeAsync();
    }

    private async Task<PlanWatcher> StartAsync()
    {
        var watcher = new PlanWatcher(
            new PlanWatcherOptions { StateDirectory = state.Root, PollInterval = TimeSpan.FromMilliseconds(100) },
            catalog,
            refusal => { lock (refusals) refusals.Add(refusal); });
        await watcher.StartAsync();
        return watcher;
    }

    /// <summary>A good plan in a folder of the given name, its id matching.</summary>
    private void AddPlan(string id)
    {
        state.AddFixture("good/plant-care-s3", id);
        var plan = state.ReadPlan(id);
        plan["id"] = id;
        state.WritePlan(id, plan);
    }

    /// <summary>A copy of a plan under a new id, leaving the workflow copy a running watcher reads alone.</summary>
    private void AddCopy(string from, string id)
    {
        var folder = Path.Combine(state.Root, "plans", id);
        Directory.CreateDirectory(folder);
        foreach (var file in Directory.EnumerateFiles(Path.Combine(state.Root, "plans", from)))
        {
            File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));
        }

        var plan = state.ReadPlan(id);
        plan["id"] = id;
        state.WritePlan(id, plan);
    }

    private static async Task UntilAsync(Func<bool> done)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (!done())
        {
            await Task.Delay(25, limit.Token);
        }
    }

    private async Task WaitForAsync(Func<bool> done, long since)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (!done())
        {
            await catalog.WaitForChangeAsync(since, limit.Token);
            since = catalog.Version;
        }
    }
}
