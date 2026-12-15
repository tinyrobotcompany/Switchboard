using Switchboard.Application.Plans;

namespace Switchboard.Infrastructure.Plans;

/// <summary>A plan file refused whole: the plan's id and a reason that names a rule, never the content.</summary>
public sealed record PlanRefusal(string Id, string Reason);

/// <summary>Where <see cref="PlanWatcher"/> finds the plans, and how often it looks.</summary>
public sealed record PlanWatcherOptions
{
    /// <summary>Switchboard's state folder; the plans are in its <c>plans/</c> folder.</summary>
    public required string StateDirectory { get; init; }

    /// <summary>How often the plan folders are checked; well within the 1 second freshness target (PIX-08).</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMilliseconds(250);

    /// <summary>A read not done by then is given up, so one blocked open (a FIFO swapped in) cannot stop the watcher.</summary>
    public TimeSpan ReadTimeout { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// How long the first scan, before the server answers, may take: plans not read by then are read on the next poll,
    /// so stalled plan folders cannot hold up Switchboard's start.
    /// </summary>
    public TimeSpan StartBudget { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>The most plans watched; the folders past it (by id) are refused once and never read.</summary>
    public int MaxPlans { get; init; } = 200;

    /// <summary>Starts a read on a thread of its own; replaced in tests to make starting fail.</summary>
    internal Func<Func<PlanRead>, Task<PlanRead>> StartRead { get; init; } = body =>
        Task.Factory.StartNew(body, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
}

/// <summary>
/// Keeps the <see cref="PlanCatalog"/> in step with <c>&lt;state&gt;/plans/</c> (#168). The folders are checked every
/// <see cref="PlanWatcherOptions.PollInterval"/>, and a plan is read again when something its reading depends on (its
/// folder's files, the workflow copies) has changed. Reads run in the background, one at a time per plan, so a plan
/// that cannot be read, or whose read never ends, never holds up the others, the start or the stop.
/// </summary>
public sealed class PlanWatcher(
    PlanWatcherOptions options,
    PlanCatalog catalog,
    Action<PlanRefusal>? onRefused = null,
    Func<string, PlanRead>? read = null) : IAsyncDisposable
{
    /// <summary>Longer than the coarsest file clock Switchboard is expected on (whole seconds on HFS+ and some NFS).</summary>
    private const long SettleMilliseconds = 2_000;

    /// <summary>How often a plan whose last read was refused is read again, in case the cause has passed.</summary>
    private const long RetryMilliseconds = 1_000;

    /// <summary>The stamp of a plan folder that could not be stamped; no real stamp starts with a NUL.</summary>
    private const string Unstampable = "\0unstampable";

    private readonly PlanFolder folder = new(options.StateDirectory);
    private readonly Func<string, PlanRead> readPlan = read ?? new PlanFolder(options.StateDirectory).Read;
    private readonly Dictionary<string, Watched> plans = new(StringComparer.Ordinal);
    private readonly HashSet<string> pastLimit = new(StringComparer.Ordinal); // Refused, reported once, not watched.
    private readonly Lock gate = new();
    private readonly CancellationTokenSource stopping = new();
    private Task? loop;
    private int running; // Reads still running, of plans watched or not: at most MaxPlans threads.
    private int disposed;

    /// <summary>
    /// Reads every plan once, waiting up to <see cref="PlanWatcherOptions.StartBudget"/> for the reads, then keeps
    /// watching until disposed. Plans not read by then are shown when their reads finish.
    /// </summary>
    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(options.PollInterval, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.MaxPlans, 1);
        cancellationToken.ThrowIfCancellationRequested();
        var reads = Scan();
        try
        {
            await Task.WhenAll(reads).WaitAsync(options.StartBudget, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await DisposeAsync(); // Never ran: the reads it began are ignored when they end.
            throw;
        }
        catch (TimeoutException)
        {
            // Some reads are slow: Switchboard starts without them.
        }

        Scan(); // Marks the reads still running past their timeout.
        lock (gate)
        {
            if (Volatile.Read(ref disposed) == 1)
            {
                return; // Stopped while starting: never watch.
            }

            loop = Task.Run(WatchAsync, CancellationToken.None);
        }
    }

    /// <summary>Stops watching. Safe to call more than once, and from several threads at once. Never waits for a read.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) == 1)
        {
            return;
        }

        await stopping.CancelAsync();
        Task? started;
        lock (gate)
        {
            started = loop; // Read under the lock StartAsync starts it in, after disposed is set: never missed.
        }

        if (started is not null)
        {
            await started;
        }

        stopping.Dispose();
    }

    private async Task WatchAsync()
    {
        using var timer = new PeriodicTimer(options.PollInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(stopping.Token))
            {
                Scan();
            }
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            // Disposed.
        }
    }

    /// <summary>Checks every plan without waiting for any read; answers the reads it started.</summary>
    private List<Task> Scan()
    {
        IReadOnlyList<string> ids;
        try
        {
            ids = folder.PlanIds();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return []; // The plans folder could not be listed this time: nothing changes until it can.
        }

        var started = new List<Task>();
        lock (gate)
        {
            if (Volatile.Read(ref disposed) == 1)
            {
                return started;
            }

            foreach (var gone in pastLimit.Except(ids).ToList())
            {
                pastLimit.Remove(gone);
                catalog.Gone(gone); // Refused past the limit, then deleted: gone like any other plan.
            }

            foreach (var gone in plans.Keys.Except(ids).ToList())
            {
                plans.Remove(gone); // A read still running for it is ignored when it ends.
                catalog.Gone(gone);
            }

            // A bound on the plans watched: the folders past it (by id) are not watched, as if removed, so a read still
            // running for one is ignored when it ends, and one back inside the limit is read afresh. Each is refused
            // (its last good state kept, marked unreadable) and reported once.
            foreach (var id in ids.Skip(options.MaxPlans))
            {
                plans.Remove(id);
                catalog.Refused(id);
                if (pastLimit.Add(id))
                {
                    Report(id, "too many plans");
                }
            }

            foreach (var id in ids.Take(options.MaxPlans))
            {
                pastLimit.Remove(id);
                if (Check(id) is { } reading)
                {
                    started.Add(reading);
                }
            }
        }

        return started;
    }

    private Task? Check(string id)
    {
        var now = Environment.TickCount64;
        if (!plans.TryGetValue(id, out var plan))
        {
            plans[id] = plan = new Watched();
        }

        string stamp;
        try
        {
            stamp = folder.Stamp(id);
        }
        catch (Exception) // A hostile plan folder must never stop the watcher: the plan is refused instead.
        {
            stamp = Unstampable;
        }

        if (stamp != plan.Stamp)
        {
            plan.Stamp = stamp;
            plan.ChangedAt = now;
        }

        if (stamp == Unstampable)
        {
            Apply(id, new PlanRead.Refused("could not be read")); // Reported once; read again once it can be stamped.
            return null;
        }

        if (plan.Reading is { IsCompleted: false } && Interlocked.Read(ref plan.RunningSince) is var since and > 0)
        {
            // One read at a time. One that has run past its timeout (an open blocked on a FIFO swapped in after the
            // checks) marks the plan unreadable once; its result is applied when it ends, and the plan read again.
            // Known limit: a read that never ends keeps only its own plan unreadable until Switchboard restarts.
            if (now - since >= (long)options.ReadTimeout.TotalMilliseconds && !plan.OverdueReported)
            {
                plan.OverdueReported = true;
                Apply(id, new PlanRead.Refused("took too long to read"));
            }

            return null;
        }

        if (plan.Reading is not null || !NeedsRead(plan, now))
        {
            return null; // Queued, or done and about to be applied; or nothing to read.
        }

        if (Volatile.Read(ref running) >= options.MaxPlans)
        {
            return null; // As many reads as plans allowed are still running (some may never end): read on a later poll.
        }

        Interlocked.Increment(ref running);
        plan.ReadStamp = stamp;
        plan.ReadStartedAt = now;
        plan.OverdueReported = false;
        Interlocked.Exchange(ref plan.RunningSince, 0);
        // Each read on a thread of its own, never the thread pool's: a read that never ends strands only that thread,
        // and no more than MaxPlans run at once, counting those of plans since removed.
        Task<PlanRead> reading;
        try
        {
            reading = options.StartRead(
            () =>
            {
                // Timed from when the read starts, not from when it was queued behind others.
                Interlocked.Exchange(ref plan.RunningSince, Environment.TickCount64);
                try
                {
                    return readPlan(id);
                }
                finally
                {
                    Interlocked.Decrement(ref running);
                }
            });
        }
        catch (Exception) // No thread for it (near the process's limit): counted back, refused, tried again later.
        {
            Interlocked.Decrement(ref running);
            plan.LastRefused = true;
            Apply(id, new PlanRead.Refused("could not be read"));
            return null;
        }

        plan.Reading = reading;
        return plan.Reading.ContinueWith(done => Finished(id, plan, done), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    /// <summary>
    /// A plan is read when its stamp changed since its last read; again until a read has started a settle time after
    /// the change (file times can be coarse, so two writes of the same length within one tick stamp alike); and again
    /// every second while its last read was refused or overdue, in case the cause has passed.
    /// </summary>
    private static bool NeedsRead(Watched plan, long now) =>
        plan.ReadStamp != plan.Stamp
        || plan.ReadStartedAt < plan.ChangedAt + SettleMilliseconds
        || (plan.LastRefused && now - plan.ReadStartedAt >= RetryMilliseconds);

    private void Finished(string id, Watched plan, Task<PlanRead> done)
    {
        lock (gate)
        {
            if (Volatile.Read(ref disposed) == 1 || !plans.TryGetValue(id, out var current) || current != plan)
            {
                return; // Stopped, or the plan went away while it was read.
            }

            plan.Reading = null;
            var result = done.IsCompletedSuccessfully ? done.Result : new PlanRead.Refused("could not be read");
            plan.LastRefused = result is PlanRead.Refused;
            Apply(id, result);
        }
    }

    private void Apply(string id, PlanRead result)
    {
        var plan = plans[id];
        switch (result)
        {
            case PlanRead.Good good:
                plan.Reported.Clear();
                catalog.Read(id, good.Plan, good.Workflow);
                break;
            case PlanRead.Refused refused:
                catalog.Refused(id);
                if (plan.Reported.Add(refused.Reason))
                {
                    Report(id, refused.Reason); // Once per reason, however the reasons alternate, until a good read.
                }

                break;
            default:
                plan.Reported.Clear();
                catalog.Gone(id);
                break;
        }
    }

    private void Report(string id, string reason)
    {
        try
        {
            onRefused?.Invoke(new PlanRefusal(id, reason));
        }
        catch (Exception)
        {
            // Reporting a refusal is best effort: it must never stop the watcher.
        }
    }

    /// <summary>What the watcher knows of one plan folder.</summary>
    private sealed class Watched
    {
        public string? Stamp { get; set; }
        public long ChangedAt { get; set; }
        public string? ReadStamp { get; set; }
        public long ReadStartedAt { get; set; } = long.MinValue / 2;
        public Task<PlanRead>? Reading { get; set; }
        public bool OverdueReported { get; set; }
#pragma warning disable SA1401, CA1051 // A field, for Interlocked: set by the read itself when it starts.
        public long RunningSince;
#pragma warning restore SA1401, CA1051
        public bool LastRefused { get; set; }
        public HashSet<string> Reported { get; } = new(StringComparer.Ordinal);
    }
}
