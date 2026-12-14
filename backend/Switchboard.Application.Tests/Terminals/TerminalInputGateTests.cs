using Switchboard.Application.Terminals;

namespace Switchboard.Application.Tests.Terminals;

public sealed class TerminalInputGateTests
{
    [Fact]
    public async Task The_same_terminal_waits_while_other_terminals_remain_usable()
    {
        var gate = new TerminalInputGate();
        var first = await gate.EnterAsync("one", CancellationToken.None);
        var waiting = gate.EnterAsync("one", CancellationToken.None);
        Assert.False(waiting.IsCompleted);
        using var other = await gate.EnterAsync("two", CancellationToken.None);
        first.Dispose();
        using var second = await waiting;
        first.Dispose(); // A duplicate dispose must not unlock the next owner's lease.
        var third = gate.EnterAsync("one", CancellationToken.None);
        Assert.False(third.IsCompleted);
        second.Dispose();
        using var last = await third;
    }

    [Fact]
    public async Task A_cancelled_wait_does_not_release_the_current_transaction()
    {
        var gate = new TerminalInputGate();
        using var first = await gate.EnterAsync("one", CancellationToken.None);
        using var cancelled = new CancellationTokenSource();
        var waiting = gate.EnterAsync("one", cancelled.Token);
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        var next = gate.EnterAsync("one", CancellationToken.None);
        Assert.False(next.IsCompleted);
        first.Dispose();
        using var second = await next;
    }
}
