namespace Switchboard.Api.Factory;

/// <summary>
/// FR6, BS7: the one lock that single starts, board reads and batch starts share, so starts are counted one at a time
/// and a board read never takes a start's run record for an ended run.
/// </summary>
public sealed class RunStartLock
{
    public SemaphoreSlim Gate { get; } = new(1, 1);
}
