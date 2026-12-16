using Switchboard.Application.Sessions;

namespace Switchboard.Infrastructure.Logs;

/// <summary>
/// Discovers Claude Code main-session logs and Codex rollouts and follows them as they grow, delivering
/// every event to an <see cref="ISessionEventSink"/> (PRD OBS-01, OBS-03; ADR-0003).
/// </summary>
/// <remarks>
/// A file-system watcher on each root triggers a check at once, and a poll every
/// <see cref="SessionLogFollowerOptions.PollInterval"/> is the fallback and safety net. Each file is read from
/// its last byte offset. A file that cannot be read is skipped until a later check; a file whose delivery
/// fails unexpectedly is reported once and no longer read. Nothing else stops. Line content is never logged
/// (PRD SEC-05).
/// </remarks>
public sealed class SessionLogFollower : IAsyncDisposable, IOlderSessions
{
    private readonly SessionLogFollowerOptions options;
    private readonly ISessionEventSink sink;
    private readonly Action<SessionLogFault>? onFault;
    private readonly Dictionary<string, FollowedFile> files = new(StringComparer.Ordinal);
    // Loaded identities outlive log rotation, like their sessions in the catalog; dormant headers are not cached here.
    private readonly Dictionary<string, SessionLogFile> codexAncestors = new(StringComparer.Ordinal);
    private readonly HashSet<string> faulted = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SessionLogFile> deleted = new(StringComparer.Ordinal); // Followed, then gone: cleared if they return.
    private readonly HashSet<string> clearedCodexPaths = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FileSystemWatcher> watchers = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim changed = new(0, 1);
    private readonly CancellationTokenSource stopping = new();
    private readonly Lock state = new();
    private readonly Lock checking = new(); // Guards the list of files; each file is read under its own gate.
    private readonly SemaphoreSlim pageLoads = new(1, 1); // One page of older sessions at a time, so pages never overlap.
    private Task? following;
    private bool started;
    private bool disposed;

    /// <param name="onFault">
    /// Told when a file stops being read because of an unexpected error, for example a bug in a reader or the
    /// sink. Read errors (permissions, a file removed meanwhile) are not faults: the file is tried again.
    /// </param>
    public SessionLogFollower(SessionLogFollowerOptions options, ISessionEventSink sink, Action<SessionLogFault>? onFault = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(sink);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.ClaudeProjectsRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.CodexSessionsRoot);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(options.PollInterval, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.StartupWindow, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(options.MaxLineBytes, 0);
        this.options = options;
        this.sink = sink;
        this.onFault = onFault;
    }

    /// <summary>
    /// Reads every log file written within the start-up window, then keeps following in the background.
    /// Completes once that first read is done. Files first seen later follow the same rule: one written
    /// before the window waits until it changes.
    /// </summary>
    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        CancellationToken stop;
        lock (state)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (started)
            {
                throw new InvalidOperationException("The follower has already started.");
            }

            cancellationToken.ThrowIfCancellationRequested(); // Before marking started, so the caller can retry.
            started = true;
            stop = stopping.Token;
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, stop);
        var oldestToRead = DateTime.UtcNow - options.StartupWindow;
        var startup = Task.Run(() => Check(oldestToRead, linked.Token), linked.Token);
        lock (state)
        {
            following = startup; // So a dispose during start-up waits for it.
        }

        try
        {
            await startup;
            lock (state)
            {
                // A dispose that ran meanwhile has cancelled stop: no loop is started after it.
                linked.Token.ThrowIfCancellationRequested();
                following = Task.Run(() => FollowAsync(stop), CancellationToken.None);
            }
        }
        catch
        {
            lock (state)
            {
                if (!disposed)
                {
                    // No loop was started, so the caller may try again. Files already read keep their place.
                    started = false;
                    following = null;
                }
            }

            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        Task? running;
        lock (state)
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            stopping.Cancel();
            running = following;
        }

        try
        {
            await (running ?? Task.CompletedTask);
        }
        catch (OperationCanceledException)
        {
            // Start-up was cancelled by this dispose or by its caller.
        }

        lock (state)
        {
            running = following; // The loop, when start-up finished just before the cancel.
        }

        await (running ?? Task.CompletedTask).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

        // Only after the loop has ended, because the loop adds watchers.
        foreach (var watcher in watchers.Values)
        {
            watcher.Dispose();
        }

        stopping.Dispose();
        changed.Dispose();
        pageLoads.Dispose();
    }

    private async Task FollowAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await changed.WaitAsync(options.PollInterval, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            Check(DateTime.UtcNow - options.StartupWindow, cancellationToken); // The window moves with time.
        }
    }

    public int Remaining
    {
        get
        {
            lock (checking)
            {
                return files.Values.Count(f => f.DormantSince is not null && f.File.Kind != SessionLogKind.CodexSubAgent);
            }
        }
    }

    /// <summary>
    /// Reads the <paramref name="count"/> most recently written files that were too old to read at start-up (issue
    /// #72), one at a time under each file's own lock, so live files keep updating meanwhile. Only files actually read
    /// count as loaded; one that cannot be read stays dormant for a later page. From then on they are followed like
    /// any other file.
    /// </summary>
    public async Task<OlderSessionsPage> LoadAsync(int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        await pageLoads.WaitAsync(cancellationToken);
        try
        {
            // Once started, a page is read in full, unless the follower itself stops.
            return await Task.Run(() => LoadPage(count, stopping.Token), CancellationToken.None);
        }
        finally
        {
            pageLoads.Release();
        }
    }

    private OlderSessionsPage LoadPage(int count, CancellationToken cancellationToken)
    {
        List<FollowedFile> page;
        lock (checking)
        {
            page = [.. files.Values.Where(f => f.DormantSince is not null && f.File.Kind != SessionLogKind.CodexSubAgent).OrderByDescending(f => f.DormantSince).Take(count)];
        }

        var loaded = 0;
        foreach (var followed in page)
        {
            lock (followed.Gate)
            {
                if (followed.DormantSince is null)
                {
                    continue; // It changed meanwhile, so a check has read it.
                }

                var seen = followed.Wake();
                if (ReadHeld(followed, new FileInfo(followed.File.Path), cancellationToken))
                {
                    loaded++;
                }
                else
                {
                    followed.Sleep(seen);
                }
            }
        }

        return new OlderSessionsPage(loaded, Remaining);
    }

    /// <summary>
    /// Lists both roots and catches up every file. Runs on one thread at a time. The list of files is guarded by a
    /// lock held only while listing; each file is read under its own.
    /// </summary>
    private void Check(DateTime oldestToRead, CancellationToken cancellationToken)
    {
        WatchRoot(options.ClaudeProjectsRoot);
        WatchRoot(options.CodexSessionsRoot);
        var found = SessionLogLayout.ClaudeMainSessions(options.ClaudeProjectsRoot)
            .Concat(SessionLogLayout.CodexRollouts(options.CodexSessionsRoot));
        var toRead = new List<(FollowedFile File, FileInfo Info, bool Wake)>();
        lock (checking)
        {
            var listed = new HashSet<string>(StringComparer.Ordinal);
            var identified = IdentifyCodex(found).ToList();
            // A Codex tree is loaded together: child activity needs its root's kind and launch metadata.
            var activeRoots = identified.Where(item =>
                    item.File.Kind is SessionLogKind.CodexRollout or SessionLogKind.CodexSubAgent
                    && (item.Info.LastWriteTimeUtc >= oldestToRead
                        || files.TryGetValue(item.File.Path, out var known) && known.DormantSince is null))
                .Select(item => item.File.SessionId).ToHashSet(StringComparer.Ordinal);
            foreach (var (file, info) in identified.OrderBy(item => item.File.Kind == SessionLogKind.CodexSubAgent ? 1 : 0))
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                listed.Add(file.Path);
                var wake = file.Kind is SessionLogKind.CodexRollout or SessionLogKind.CodexSubAgent && activeRoots.Contains(file.SessionId);
                if (Register(file, info, wake ? DateTime.MinValue : oldestToRead) is { } followed)
                {
                    toRead.Add((followed, info, wake));
                }
            }

            // The sub-agents of each Claude session being read, after it: never those of a session too old to read
            // yet, and never as older sessions of their own (issue #30). Once listed they are read in full.
            var sessions = files.Values.Where(f => f.File.Kind == SessionLogKind.ClaudeMainSession && f.DormantSince is null).ToList();
            foreach (var (file, info) in sessions.SelectMany(session => SessionLogLayout.ClaudeSubAgents(session.File)))
            {
                listed.Add(file.Path);
                if (Register(file, info, DateTime.MinValue) is { } followed)
                {
                    toRead.Add((followed, info, false));
                }
            }

            ForgetDeletedFiles(listed);
        }

        foreach (var (followed, info, wake) in toRead)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            // A file a page of older sessions is reading is caught up at the next check, so live files never wait.
            if (!followed.Gate.TryEnter())
            {
                continue;
            }

            try
            {
                if (wake && followed.DormantSince is not null) followed.Wake();
                ReadHeld(followed, info, cancellationToken);
            }
            finally
            {
                followed.Gate.Exit();
            }
        }
    }

    /// <summary>The followed file for a listed one, added when first seen; null for a file given up on.</summary>
    private IEnumerable<(SessionLogFile File, FileInfo Info)> IdentifyCodex(IEnumerable<(SessionLogFile File, FileInfo Info)> found)
    {
        var identified = new List<(SessionLogFile File, FileInfo Info)>();
        var identities = new Dictionary<string, SessionLogFile>(codexAncestors, StringComparer.Ordinal);
        foreach (var (file, info) in found)
        {
            if (file.Kind != SessionLogKind.CodexRollout) { identified.Add((file, info)); continue; }
            try
            {
                var identity = files.TryGetValue(file.Path, out var known) ? known.File : CodexLogIdentity.Identify(file);
                // Clear the previous owner once, even if the replacement header is still empty or partial.
                if (deleted.TryGetValue(file.Path, out var previous) && clearedCodexPaths.Add(file.Path))
                    FollowedFile.Active(previous, options.MaxLineBytes).ClearSession(sink);
                if (identity is null) continue;
                identities[file.SessionId] = identity;
                identified.Add((identity, info));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        foreach (var (file, info) in identified)
        {
            // Once resolved, a child's routing survives rotation/deletion of an ancestor's log.
            var resolved = file.Kind == SessionLogKind.CodexSubAgent && !files.ContainsKey(file.Path)
                ? CodexLogIdentity.Resolve(file, identities) : file;
            if (resolved is not null) yield return (resolved, info);
        }
    }

    private FollowedFile? Register(SessionLogFile file, FileInfo info, DateTime oldestToRead)
    {
        if (faulted.Contains(file.Path))
        {
            return null;
        }

        if (!files.TryGetValue(file.Path, out var followed))
        {
            try
            {
                followed = info.LastWriteTimeUtc < oldestToRead
                    ? FollowedFile.Dormant(file, options.MaxLineBytes, info.Length, info.LastWriteTimeUtc)
                    : FollowedFile.Active(file, options.MaxLineBytes);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null; // Removed meanwhile: the next check decides.
            }

            if (deleted.Remove(file.Path))
            {
                if (clearedCodexPaths.Remove(file.Path)) followed.MarkCleared();
                else followed.ClearSession(sink);
            }
            files.Add(file.Path, followed);
        }

        return followed;
    }

    /// <summary>Catches the file up; the caller holds its gate. False when it could not be read or was given up on.</summary>
    private bool ReadHeld(FollowedFile followed, FileInfo info, CancellationToken cancellationToken)
    {
        try
        {
            if (followed.File.Kind is SessionLogKind.CodexRollout or SessionLogKind.CodexSubAgent
                && followed.NeedsIdentityRefresh(info.Length, info.LastWriteTimeUtc)
                && !RefreshCodexIdentity(followed)) return false;
            followed.CatchUp(info.Length, info.LastWriteTimeUtc, sink, cancellationToken);
            if (followed.DormantSince is null && followed.File.Kind is SessionLogKind.CodexRollout or SessionLogKind.CodexSubAgent)
            {
                lock (checking)
                    codexAncestors[followed.File.SubAgent?.AgentId ?? followed.File.SessionId] = followed.File;
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Unreadable, or removed meanwhile: only this file waits for the next check. The exception is not
            // reported, because nothing here may carry line content into a log (PRD SEC-05).
            return false;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // A bug in a reader or the sink, including a cancellation error while the follower is not stopping.
            // Reading on could deliver a half-applied file, so this file stops
            // and is reported once, by path and exception type only; every other file goes on.
            lock (checking)
            {
                faulted.Add(followed.File.Path);
                files.Remove(followed.File.Path);
            }

            var cause = ex is DeliveryFailedException ? ex.InnerException! : ex;
            Report(new SessionLogFault(followed.File.Path, cause.GetType().Name));
            return false;
        }
    }

    /// <summary>Replacement is an identity boundary, whether or not a scan observed the path missing.</summary>
    private bool RefreshCodexIdentity(FollowedFile followed)
    {
        var old = followed.File;
        followed.BeginIdentityRefresh(sink);
        var raw = new SessionLogFile(old.Path, old.SubAgent?.AgentId ?? old.SessionId, SessionLogKind.CodexRollout);
        var identity = CodexLogIdentity.Identify(raw);
        if (identity is null) return false;
        lock (checking)
        {
            var identities = new Dictionary<string, SessionLogFile>(codexAncestors, StringComparer.Ordinal);
            foreach (var other in files.Values.Select(f => f.File)
                .Where(f => f.Kind is SessionLogKind.CodexRollout or SessionLogKind.CodexSubAgent))
                identities[other.SubAgent?.AgentId ?? other.SessionId] = other;
            identities[raw.SessionId] = identity;
            var resolved = CodexLogIdentity.Resolve(identity, identities);
            if (resolved is null) return false;
            followed.SetIdentity(resolved);
        }
        return true;
    }

    /// <summary>A failing fault callback must not stop the other files, so its own errors are dropped.</summary>
    private void Report(SessionLogFault fault)
    {
        try
        {
            onFault?.Invoke(fault);
        }
        catch (Exception)
        {
            // Nothing else can report it without risking the follow loop.
        }
    }

    /// <summary>
    /// Drops files that no longer exist, so a long run does not keep them. A file only missing from one listing
    /// (its folder was briefly unreadable) is kept. A file that comes back starts with a cleared session and is read from the start.
    /// </summary>
    private void ForgetDeletedFiles(HashSet<string> listed)
    {
        foreach (var path in files.Keys.Where(path => !listed.Contains(path) && !File.Exists(path)).ToList())
        {
            deleted[path] = files[path].File;
            files.Remove(path);
        }
    }

    /// <summary>Watches a root once it exists. Without a watcher, polling still finds every change.</summary>
    private void WatchRoot(string root)
    {
        if (watchers.ContainsKey(root) || !Directory.Exists(root) || stopping.IsCancellationRequested)
        {
            return;
        }

        var watcher = new FileSystemWatcher(root)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
        };
        watcher.Changed += (_, _) => Signal();
        watcher.Created += (_, _) => Signal();
        watcher.Renamed += (_, _) => Signal();
        watcher.Deleted += (_, _) => Signal();
        watcher.Error += (_, _) => Signal();
        try
        {
            watcher.EnableRaisingEvents = true;
            watchers.Add(root, watcher);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            watcher.Dispose(); // For example, the watch limit is reached: polling alone remains.
        }
    }

    private void Signal()
    {
        try
        {
            changed.Release();
        }
        catch (Exception ex) when (ex is SemaphoreFullException or ObjectDisposedException)
        {
            // A check is already pending, or the follower has stopped.
        }
    }
}
