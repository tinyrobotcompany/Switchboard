using System.Collections.Concurrent;

namespace Switchboard.Application.Terminals;

/// <summary>Serializes a shell-control transaction with browser keystrokes and resizes for the same terminal.</summary>
public sealed class TerminalInputGate
{
    private readonly ConcurrentDictionary<string, SemaphoreSlim> gates = new(StringComparer.Ordinal);

    /// <summary>Browser input is never queued into a dialog a control transaction may have changed.</summary>
    public IDisposable? TryEnter(string id)
    {
        var gate = gates.GetOrAdd(id, _ => new SemaphoreSlim(1, 1));
        return gate.Wait(0) ? new Lease(gate) : null;
    }

    public async Task<IDisposable> EnterAsync(string id, CancellationToken cancellationToken)
    {
        var gate = gates.GetOrAdd(id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        return new Lease(gate);
    }

    private sealed class Lease(SemaphoreSlim gate) : IDisposable
    {
        private SemaphoreSlim? held = gate;
        public void Dispose() => Interlocked.Exchange(ref held, null)?.Release();
    }
}
