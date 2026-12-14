using System.Net.WebSockets;
using System.Text.Json;
using Switchboard.Application.Terminals;

namespace Switchboard.Api.Terminals;

/// <summary>
/// <c>/api/terminals/{id}/socket</c> (SWB-061, #44): a live terminal over a WebSocket (PRD CTL-02). The guard has
/// already checked Host, Origin and the session cookie (ADR-0004); this endpoint attaches only to terminals Switchboard
/// started (ADR-0004 §7).
/// <list type="bullet">
/// <item>To the browser: binary messages. The first is the current screen, then everything the terminal writes.</item>
/// <item>From the browser: a binary message is typed as it is; a text message must be
/// <c>{"type":"resize","columns":C,"rows":R}</c>. Anything else, or a message over 64 KiB, closes the socket.</item>
/// </list>
/// When the terminal ends, the socket closes normally. Closing the socket leaves the agent running.
/// </summary>
public static class TerminalSocket
{
    public const int MaxMessageBytes = 64 * 1024;

    private static readonly TimeSpan CloseHandshake = TimeSpan.FromSeconds(2);

    public static async Task RunAsync(HttpContext context, string id, ITerminalHost terminals, TerminalInputGate inputGate)
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        await using var terminal = await terminals.AttachAsync(id, context.RequestAborted);
        if (terminal is null)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        var sending = new SemaphoreSlim(1, 1);
        await SendAsync(socket, sending, terminal.Screen, stopping.Token);

        var output = ForwardOutputAsync(socket, sending, terminal, stopping.Token);
        var input = ForwardInputAsync(socket, sending, terminal, inputGate, id, stopping.Token);
        if (await Task.WhenAny(output, input) == output)
        {
            // The terminal ended and the close was sent: give the browser a moment to answer it.
            await Task.WhenAny(input, Task.Delay(CloseHandshake, CancellationToken.None));
        }

        await stopping.CancelAsync();
        await Task.WhenAll(Quietly(output), Quietly(input));
    }

    private static async Task ForwardOutputAsync(WebSocket socket, SemaphoreSlim sending, ITerminalConnection terminal, CancellationToken stopping)
    {
        await foreach (var chunk in terminal.ReadOutputAsync(stopping))
        {
            await SendAsync(socket, sending, chunk, stopping);
        }

        await CloseAsync(socket, sending, WebSocketCloseStatus.NormalClosure, "The terminal ended.", stopping);
    }

    private static async Task ForwardInputAsync(WebSocket socket, SemaphoreSlim sending, ITerminalConnection terminal, TerminalInputGate inputGate, string id, CancellationToken stopping)
    {
        var buffer = new byte[16 * 1024];
        var message = new MemoryStream();
        while (true)
        {
            var received = await socket.ReceiveAsync(buffer, stopping);
            if (received.MessageType == WebSocketMessageType.Close)
            {
                await CloseAsync(socket, sending, WebSocketCloseStatus.NormalClosure, "Closed.", stopping);
                return;
            }

            message.Write(buffer, 0, received.Count);
            if (message.Length > MaxMessageBytes)
            {
                await CloseAsync(socket, sending, WebSocketCloseStatus.MessageTooBig, "Messages are limited to 64 KiB.", stopping);
                return;
            }

            if (!received.EndOfMessage)
            {
                continue;
            }

            var bytes = message.ToArray();
            message.SetLength(0);
            var resize = received.MessageType == WebSocketMessageType.Text ? Resize(bytes) : null;
            if (received.MessageType == WebSocketMessageType.Text && resize is null)
            {
                await CloseAsync(socket, sending, WebSocketCloseStatus.InvalidPayloadData, "Only resize messages are accepted as text.", stopping);
                return;
            }

            try
            {
                using var inputLease = inputGate.TryEnter(id);
                if (inputLease is null)
                {
                    await CloseAsync(socket, sending, WebSocketCloseStatus.PolicyViolation,
                        "Input paused for shell control. Reload the page to reconnect before typing again.", stopping);
                    return;
                }
                await (resize is var (columns, rows)
                    ? terminal.ResizeAsync(columns, rows, stopping)
                    : terminal.SendAsync(bytes, stopping));
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                // For example the terminal ended, or tmux refused the command: the browser must not keep typing into nothing.
                await CloseAsync(socket, sending, WebSocketCloseStatus.InternalServerError, "The terminal did not accept the input.", stopping);
                return;
            }
        }
    }

    /// <summary>The size from <c>{"type":"resize","columns":C,"rows":R}</c> with both in 1 to 1000, otherwise null.</summary>
    private static (int Columns, int Rows)? Resize(byte[] text)
    {
        try
        {
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String && type.GetString() == "resize"
                && root.TryGetProperty("columns", out var columns) && columns.ValueKind == JsonValueKind.Number
                && columns.TryGetInt32(out var c) && c is >= 1 and <= 1000
                && root.TryGetProperty("rows", out var rows) && rows.ValueKind == JsonValueKind.Number
                && rows.TryGetInt32(out var r) && r is >= 1 and <= 1000
                ? (c, r)
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static async Task SendAsync(WebSocket socket, SemaphoreSlim sending, ReadOnlyMemory<byte> data, CancellationToken stopping)
    {
        await sending.WaitAsync(stopping);
        try
        {
            await socket.SendAsync(data, WebSocketMessageType.Binary, endOfMessage: true, stopping);
        }
        finally
        {
            sending.Release();
        }
    }

    private static async Task CloseAsync(
        WebSocket socket, SemaphoreSlim sending, WebSocketCloseStatus status, string reason, CancellationToken stopping)
    {
        await sending.WaitAsync(stopping);
        try
        {
            if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                await socket.CloseOutputAsync(status, reason, stopping);
            }
        }
        finally
        {
            sending.Release();
        }
    }

    /// <summary>Waits for a forwarding loop that may have been stopped, or whose browser went away.</summary>
    private static async Task Quietly(Task forwarding)
    {
        try
        {
            await forwarding;
        }
        catch (Exception error) when (error is OperationCanceledException or WebSocketException)
        {
            // Stopped on purpose, or the browser closed the connection without a close message.
        }
    }
}
