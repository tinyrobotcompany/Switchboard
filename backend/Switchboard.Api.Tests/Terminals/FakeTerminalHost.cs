using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Switchboard.Application.Terminals;

namespace Switchboard.Api.Tests.Terminals;

/// <summary>A terminal host with one attachable terminal, recording what the socket asks of it.</summary>
public sealed class FakeTerminalHost : ITerminalHost, ITerminalTyping
{
    private readonly Lock linesGate = new();
    private readonly List<(string Terminal, string Line)> lines = [];

    /// <summary>Every line typed into a terminal, in order (#171: the planner's notice).</summary>
    public IReadOnlyList<(string Terminal, string Line)> Lines
    {
        get
        {
            lock (linesGate)
            {
                return [.. lines];
            }
        }
    }

    /// <summary>When set, typing into a terminal fails with what it returns for that terminal, as a failing send-keys.</summary>
    public Func<string, Exception?>? TypeFailure { get; set; }

    /// <summary>When set, a line is typed only once this completes, as a slow send-keys.</summary>
    public TaskCompletionSource? TypeHold { get; set; }

    /// <summary>How many lines are being typed now, and the most ever typed at once into one terminal.</summary>
    public int MostTypingAtOnce { get; private set; }

    private readonly Dictionary<string, int> typing = [];

    public async Task<bool> TypeLineAsync(string id, string line, CancellationToken cancellationToken)
    {
        if (!Listed.Any(t => t.Id == id))
        {
            return false;
        }

        if (TypeFailure?.Invoke(id) is { } failure)
        {
            throw failure;
        }

        lock (linesGate)
        {
            typing[id] = typing.GetValueOrDefault(id) + 1;
            MostTypingAtOnce = Math.Max(MostTypingAtOnce, typing[id]);
        }

        try
        {
            if (TypeHold is { } hold)
            {
                await hold.Task;
            }

            lock (linesGate)
            {
                lines.Add((id, line));
            }

            return true;
        }
        finally
        {
            lock (linesGate)
            {
                typing[id]--;
            }
        }
    }

    public const string KnownId = "6f1c1b7e-2f4f-4c55-9d8a-3f1f1e0f9a01";

    public FakeTerminal Terminal { get; } = new();

    public List<string> AttachRequests { get; } = [];

    public Task<ITerminalConnection?> AttachAsync(string id, CancellationToken cancellationToken)
    {
        lock (AttachRequests)
        {
            AttachRequests.Add(id);
        }

        return Task.FromResult<ITerminalConnection?>(id == KnownId ? Terminal : null);
    }

    public List<TerminalStart> Starts { get; } = [];

    public List<string> Stops { get; } = [];

    public List<CancellationToken> StartTokens { get; } = [];

    /// <summary>Runs once a start is recorded; an exception it returns fails the start then.</summary>
    public Func<TerminalStart, Exception?>? AfterStart { get; set; }

    /// <summary>When set, starting and stopping fail with it, as when tmux fails.</summary>
    public Exception? Failure { get; set; }

    public Task<OwnedTerminal> StartAsync(TerminalStart start, CancellationToken cancellationToken)
    {
        if (Failure is not null)
        {
            return Task.FromException<OwnedTerminal>(Failure);
        }

        StartTokens.Add(cancellationToken);
        Starts.Add(start);
        if (AfterStart?.Invoke(start) is { } late)
        {
            return Task.FromException<OwnedTerminal>(late); // Failed after the agent may have started.
        }

        var started = new OwnedTerminal(start.Id ?? KnownId, start.Agent, start.ProjectDirectory, new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero));
        return Hold is { } hold ? hold.Task.ContinueWith(_ => started, TaskScheduler.Default) : Task.FromResult(started);
    }

    /// <summary>When set, a start is recorded at once but finishes only when this completes, as a slow tmux.</summary>
    public TaskCompletionSource? Hold { get; set; }

    /// <summary>What <see cref="ListAsync"/> answers.</summary>
    public List<OwnedTerminal> Listed { get; } = [];

    public int ListRequests { get; private set; }

    /// <summary>When set, listing answers only once this completes, as a slow tmux.</summary>
    public TaskCompletionSource? ListHold { get; set; }

    /// <summary>Completes when a listing starts waiting on <see cref="ListHold"/>.</summary>
    public TaskCompletionSource ListWaiting { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>When set, listing fails with it, as a tmux that cannot answer.</summary>
    public Exception? ListFailure { get; set; }

    /// <summary>When true, a listing answers with the terminals there when it was asked, as tmux does, even if held.</summary>
    public bool ListAsAsked { get; set; }

    /// <summary>When set, asked before each listing; the exception it returns, if any, fails that one listing.</summary>
    public Func<Exception?>? ListHook { get; set; }

    public async Task<IReadOnlyList<OwnedTerminal>> ListAsync(CancellationToken cancellationToken)
    {
        ListRequests++;
        if (ListFailure is not null)
        {
            throw ListFailure;
        }

        if (ListHook?.Invoke() is { } once)
        {
            throw once;
        }

        IReadOnlyList<OwnedTerminal>? asked = ListAsAsked ? [.. Listed] : null;
        if (ListHold is { } hold)
        {
            ListWaiting.TrySetResult();
            await hold.Task;
        }

        return asked ?? [.. Listed];
    }

    /// <summary>When set, keeping a session for a terminal fails with it; listing still answers.</summary>
    public Exception? RecordFailure { get; set; }

    /// <summary>Each session recorded for a terminal, as (terminal, session).</summary>
    public List<(string Terminal, string Session)> Recorded { get; } = [];

    public Task<bool> RecordSessionAsync(string id, string sessionId, CancellationToken cancellationToken)
    {
        if (RecordFailure is not null)
        {
            return Task.FromException<bool>(RecordFailure);
        }

        Recorded.Add((id, sessionId));
        var index = Listed.FindIndex(t => t.Id == id);
        if (index >= 0)
        {
            Listed[index] = Listed[index] with { SessionId = sessionId };
        }

        return Task.FromResult(index >= 0);
    }

    public TaskCompletionSource? StopEntered { get; set; }

    public TaskCompletionSource? StopHold { get; set; }

    public async Task<bool> StopAsync(string id, CancellationToken cancellationToken)
    {
        if (Failure is not null)
        {
            throw Failure;
        }

        Stops.Add(id);
        StopEntered?.TrySetResult();
        if (StopHold is { } hold) await hold.Task;
        return id == KnownId;
    }
}

public sealed class FakeTerminal : ITerminalConnection
{
    private readonly Channel<ReadOnlyMemory<byte>> output = Channel.CreateUnbounded<ReadOnlyMemory<byte>>();
    private readonly Channel<byte[]> keys = Channel.CreateUnbounded<byte[]>();
    private readonly TaskCompletionSource closed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public ReadOnlyMemory<byte> Screen { get; } = "SCREEN"u8.ToArray();

    public List<(int Columns, int Rows)> Resizes { get; } = [];

    public List<byte[]> Typed { get; } = [];

    /// <summary>When true, typing fails as when tmux refuses the command.</summary>
    public bool RefuseInput { get; set; }

    /// <summary>Completes when the socket closes its view of the terminal.</summary>
    public Task Closed => closed.Task;

    public void Write(ReadOnlySpan<byte> data) => output.Writer.TryWrite(data.ToArray());

    public void End() => output.Writer.TryComplete();

    public async Task<byte[]> NextKeysAsync() => await keys.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(30));

    public async IAsyncEnumerable<ReadOnlyMemory<byte>> ReadOutputAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var chunk in output.Reader.ReadAllAsync(cancellationToken))
        {
            yield return chunk;
        }
    }

    public Task SendAsync(ReadOnlyMemory<byte> keys, CancellationToken cancellationToken)
    {
        if (RefuseInput)
        {
            return Task.FromException(new InvalidOperationException("tmux refused the keys"));
        }

        var copy = keys.ToArray();
        lock (Typed)
        {
            Typed.Add(copy);
        }

        this.keys.Writer.TryWrite(copy);
        return Task.CompletedTask;
    }

    public Task ResizeAsync(int columns, int rows, CancellationToken cancellationToken)
    {
        lock (Resizes)
        {
            Resizes.Add((columns, rows));
        }

        keys.Writer.TryWrite([]); // Lets a test wait for the resize like for keys.
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        closed.TrySetResult();
        return ValueTask.CompletedTask;
    }
}
