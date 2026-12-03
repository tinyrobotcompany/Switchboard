using Switchboard.Application.Sessions;

namespace Switchboard.Infrastructure.Logs;

/// <summary>
/// Discovers Claude Code main-session logs and Codex rollouts and follows them as they grow, delivering
/// every event to an <see cref="ISessionEventSink"/> (PRD OBS-01, OBS-03; ADR-0003).
/// </summary>
/// <remarks>
/// A file-system watcher on each root triggers a check at once, and a poll every
/// <see cref="SessionLogFollowerOptions.PollInterval"/> is the fallback and safety net. Each file is read from
/// its last byte offset. A file that cannot be read is skipped until a later check; nothing else stops.
/// Line content is never logged (PRD SEC-05).
/// </remarks>
public sealed class SessionLogFollower : IAsyncDisposable
{
    private readonly SessionLogFollowerOptions options;
    private readonly ISessionEventSink sink;
    private readonly Dictionary<string, FollowedFile> files = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FileSystemWatcher> watchers = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim changed = new(0, 1);
    private readonly CancellationTokenSource stopping = new();
    private Task? following;
    private bool disposed;

    public SessionLogFollower(SessionLogFollowerOptions options, ISessionEventSink sink)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(sink);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.ClaudeProjectsRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.CodexSessionsRoot);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(options.PollInterval, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.StartupWindow, TimeSpan.Zero);
        this.options = options;
        this.sink = sink;
    }

    /// <summary>
    /// Reads every log file written within the start-up window, then keeps following in the background.
    /// Completes once that first read is done.
    /// </summary>
    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (following is not null)
        {
            throw new InvalidOperationException("The follower has already started.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, stopping.Token);
        var oldestToRead = DateTime.UtcNow - options.StartupWindow;
        // Kept in following, so a dispose during start-up waits for it.
        following = Task.Run(() => Check(oldestToRead, linked.Token), linked.Token);
        await following;
        linked.Token.ThrowIfCancellationRequested();
        following = Task.Run(() => FollowAsync(stopping.Token), CancellationToken.None);
    }

    public async ValueTask DisposeAsync()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        await stopping.CancelAsync();
        try
        {
            await (following ?? Task.CompletedTask);
        }
        catch (OperationCanceledException)
        {
            // Start-up was cancelled by this dispose or by its caller.
        }

        // Only after the loop has ended, because the loop adds watchers.
        foreach (var watcher in watchers.Values)
        {
            watcher.Dispose();
        }

        stopping.Dispose();
        changed.Dispose();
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

            // After start-up every new file is read in full, whatever its age.
            Check(oldestToRead: DateTime.MinValue, cancellationToken);
        }
    }

    /// <summary>Lists both roots and catches up every file. Runs on one thread at a time.</summary>
    private void Check(DateTime oldestToRead, CancellationToken cancellationToken)
    {
        WatchRoot(options.ClaudeProjectsRoot);
        WatchRoot(options.CodexSessionsRoot);
        var found = SessionLogLayout.ClaudeMainSessions(options.ClaudeProjectsRoot)
            .Concat(SessionLogLayout.CodexRollouts(options.CodexSessionsRoot));
        foreach (var (file, info) in found)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            CatchUp(file, info, oldestToRead, cancellationToken);
        }
    }

    private void CatchUp(SessionLogFile file, FileInfo info, DateTime oldestToRead, CancellationToken cancellationToken)
    {
        try
        {
            var length = info.Length;
            var writtenAt = info.LastWriteTimeUtc;
            if (!files.TryGetValue(file.Path, out var followed))
            {
                followed = writtenAt < oldestToRead
                    ? FollowedFile.Dormant(file, length, writtenAt)
                    : FollowedFile.Active(file);
                files.Add(file.Path, followed);
            }

            followed.CatchUp(length, writtenAt, sink, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Unreadable, or removed meanwhile: only this file waits for the next check. The exception is not
            // reported, because nothing here may carry line content into a log (PRD SEC-05).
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
