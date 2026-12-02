namespace Switchboard.Domain.Sessions;

/// <summary>Counts of ignored and unrecognised lines, and the latest unrecognised lines word for word.</summary>
public sealed class Diagnostics
{
    public const int KeptUnrecognisedLines = 50;

    private readonly Queue<UnrecognisedEntry> recent = new();

    public int Ignored { get; private set; }
    public int Unrecognised { get; private set; }
    public IReadOnlyList<UnrecognisedEntry> RecentUnrecognised => [.. recent];

    internal void CountIgnored() => Ignored++;

    internal void Keep(UnrecognisedEntry entry)
    {
        Unrecognised++;
        recent.Enqueue(entry);
        if (recent.Count > KeptUnrecognisedLines)
        {
            recent.Dequeue();
        }
    }
}
