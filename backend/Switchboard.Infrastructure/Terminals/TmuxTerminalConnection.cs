using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Channels;
using Switchboard.Application.Terminals;

namespace Switchboard.Infrastructure.Terminals;

/// <summary>
/// A live view of one terminal through its own tmux control-mode client (ADR-0002): <c>%output</c> carries what the
/// terminal writes, and commands written to the client's input type keys (<c>send-keys -H</c>, hex, so tmux
/// interprets no character) and resize the window. Closing the view ends only this client; the agent keeps running.
/// </summary>
internal sealed class TmuxTerminalConnection : ITerminalConnection
{
    private const int MaxSize = 1000;
    private const int KeysPerCommand = 512;

    private readonly Process client;
    private readonly string target;
    private readonly ControlModeParser parser = new();
    private readonly Channel<ReadOnlyMemory<byte>> output = Channel.CreateBounded<ReadOnlyMemory<byte>>(
        new BoundedChannelOptions(1024) { SingleReader = true, SingleWriter = true });

    // Every command this client sends gets exactly one reply, in order.
    private readonly Queue<TaskCompletionSource<ControlModeEvent.Reply>> replies = new();
    private readonly SemaphoreSlim writing = new(1, 1);
    private readonly Task reading;
    // Cancelled when the view closes, so the reader never waits for room in the output queue that nobody empties.
    private readonly CancellationTokenSource closing = new();
    private const int SnapshotReplies = 2; // The screen and the cursor, sent first, on one line.

    private volatile bool forwarding;
    private int repliesSeen;
    private bool ended; // Guarded by replies: once true, no command is queued.

    private TmuxTerminalConnection(Process client, string id)
    {
        this.client = client;
        target = $"={id}:";
        reading = ReadClientAsync();
    }

    public ReadOnlyMemory<byte> Screen { get; private set; }

    public static async Task<ITerminalConnection> OpenAsync(ProcessStartInfo info, string id, CancellationToken cancellationToken)
    {
        info.RedirectStandardInput = true;
        info.RedirectStandardError = false; // Never read, so a full pipe could not stall the client.
        var client = Process.Start(info) ?? throw new TmuxException($"{info.FileName} did not start.");
        var connection = new TmuxTerminalConnection(client, id);
        try
        {
            await connection.ReadScreenAsync(cancellationToken);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    public async IAsyncEnumerable<ReadOnlyMemory<byte>> ReadOutputAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var chunk in output.Reader.ReadAllAsync(cancellationToken))
        {
            yield return chunk;
        }
    }

    public async Task SendAsync(ReadOnlyMemory<byte> keys, CancellationToken cancellationToken)
    {
        for (var start = 0; start < keys.Length; start += KeysPerCommand)
        {
            var chunk = keys.Slice(start, Math.Min(KeysPerCommand, keys.Length - start));
            var hex = string.Join(' ', chunk.ToArray().Select(key => key.ToString("x2", CultureInfo.InvariantCulture)));
            await SendCommandAsync($"send-keys -t {target} -H {hex}", cancellationToken);
        }
    }

    public async Task ResizeAsync(int columns, int rows, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(columns, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(columns, MaxSize);
        ArgumentOutOfRangeException.ThrowIfLessThan(rows, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rows, MaxSize);
        await SendCommandAsync(
            string.Create(CultureInfo.InvariantCulture, $"resize-window -t {target} -x {columns} -y {rows}"), cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        await closing.CancelAsync();
        EndClient();
        await reading; // Ends once the client has ended and nothing waits for the output queue.
        client.Dispose();
        writing.Dispose();
        closing.Dispose();
    }

    /// <summary>
    /// The screen and the cursor as one snapshot: both commands go on one line, so tmux runs them back to back without
    /// reading the pane in between. Output before the snapshot's last reply is already in it, so only later output is
    /// forwarded.
    /// </summary>
    private async Task ReadScreenAsync(CancellationToken cancellationToken)
    {
        var snapshot = await SendCommandsAsync(
            [$"capture-pane -p -e -t {target}", $"display-message -p -t {target} \"#{{cursor_x}} #{{cursor_y}} #{{bracket_paste_flag}}\""],
            cancellationToken);
        var lines = snapshot[0].Lines;
        var position = Encoding.ASCII.GetString(snapshot[1].Lines.Single()).Split(' ');

        var drawn = new List<byte>("\u001b[H\u001b[2J"u8.ToArray());
        for (var i = 0; i < lines.Count; i++)
        {
            drawn.AddRange(lines[i]);
            drawn.AddRange(i < lines.Count - 1 ? "\r\n"u8.ToArray() : []);
        }

        var x = int.Parse(position[0], CultureInfo.InvariantCulture) + 1;
        var y = int.Parse(position[1], CultureInfo.InvariantCulture) + 1;
        // Whether the agent takes pastes in brackets: the page's terminal learns it only from output, so one opened
        // after the agent turned it on must be told, or a paste (a dropped image's path) arrives as typed keys. tmux 3.4
        // (Ubuntu 24.04) cannot say and answers nothing: both agents Switchboard runs always take pastes in brackets.
        var pastes = position is [_, _, "0", ..] ? "\u001b[?2004l" : "\u001b[?2004h";
        drawn.AddRange(Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{pastes}\u001b[0m\u001b[{y};{x}H")));
        Screen = drawn.ToArray();
    }

    private Task SendCommandAsync(string command, CancellationToken cancellationToken) =>
        SendCommandsAsync([command], cancellationToken);

    /// <summary>
    /// Sends the commands on one line and completes with tmux's replies, one per command, so a command tmux refuses, or
    /// one sent after the terminal ended, fails instead of being lost. Lines are written in call order and tmux replies
    /// in that order. A line is always written whole, so cancelling never leaves half a command; cancelling while the
    /// replies are awaited ends this client, which fails every queued command.
    /// </summary>
    private async Task<ControlModeEvent.Reply[]> SendCommandsAsync(string[] commands, CancellationToken cancellationToken)
    {
        var waiting = commands
            .Select(_ => new TaskCompletionSource<ControlModeEvent.Reply>(TaskCreationOptions.RunContinuationsAsynchronously))
            .ToArray();
        await writing.WaitAsync(cancellationToken);
        try
        {
            lock (replies)
            {
                if (ended)
                {
                    throw new TmuxException("The terminal has ended.");
                }

                foreach (var reply in waiting)
                {
                    replies.Enqueue(reply);
                }
            }

            var line = string.Join(" ; ", commands) + "\n";
            await client.StandardInput.BaseStream.WriteAsync(Encoding.UTF8.GetBytes(line), CancellationToken.None);
            await client.StandardInput.BaseStream.FlushAsync(CancellationToken.None);
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException)
        {
            // The client is gone. Ending it ends the reader, which fails every queued command, this one included.
            EndClient();
            throw new TmuxException("The terminal has ended.");
        }
        finally
        {
            writing.Release();
        }

        try
        {
            return await Task.WhenAll(waiting.Select(reply => reply.Task)).WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            EndClient();
            throw;
        }
    }

    /// <summary>Ends this control client only; the session and its agent keep running.</summary>
    private void EndClient()
    {
        try
        {
            if (!client.HasExited)
            {
                client.Kill();
            }
        }
        catch (InvalidOperationException)
        {
            // It ended on its own in the meantime.
        }
    }

    private async Task ReadClientAsync()
    {
        var stream = client.StandardOutput.BaseStream;
        var pending = new List<byte>();
        var buffer = new byte[64 * 1024];
        try
        {
            int read;
            while ((read = await stream.ReadAsync(buffer)) > 0)
            {
                var start = 0;
                for (var i = 0; i < read; i++)
                {
                    if (buffer[i] != (byte)'\n')
                    {
                        continue;
                    }

                    pending.AddRange(buffer.AsSpan(start, i - start));
                    if (!await HandleAsync(parser.ParseLine(pending.ToArray())))
                    {
                        return;
                    }

                    pending.Clear();
                    start = i + 1;
                }

                pending.AddRange(buffer.AsSpan(start, read - start));
            }
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested)
        {
            // The view closed while output was waiting for a reader.
        }
        finally
        {
            output.Writer.TryComplete();
            lock (replies)
            {
                ended = true;
                while (replies.TryDequeue(out var reply))
                {
                    reply.TrySetException(new TmuxException("The terminal ended before tmux replied."));
                }
            }
        }
    }

    /// <summary>Acts on one line; false once the terminal has ended.</summary>
    private async Task<bool> HandleAsync(ControlModeEvent? line)
    {
        switch (line)
        {
            case ControlModeEvent.Output { Data: var data } when forwarding:
                await output.Writer.WriteAsync(data, closing.Token);
                return true;
            case ControlModeEvent.Reply reply:
                TaskCompletionSource<ControlModeEvent.Reply>? waiting;
                lock (replies)
                {
                    replies.TryDequeue(out waiting);
                }

                // Output before the snapshot's last reply is already in the screen; only later output is new.
                forwarding = ++repliesSeen >= SnapshotReplies;
                if (reply.Failed)
                {
                    waiting?.TrySetException(new TmuxException(
                        $"tmux refused a command: {string.Join(" ", reply.Lines.Select(Encoding.UTF8.GetString))}"));
                }
                else
                {
                    waiting?.TrySetResult(reply);
                }

                return true;
            case ControlModeEvent.Exited:
                return false;
            default:
                return true;
        }
    }
}
