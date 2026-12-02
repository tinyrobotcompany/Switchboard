namespace Switchboard.Domain.Sessions;

/// <summary>
/// Token counts. <see cref="Reasoning"/> is part of <see cref="Output"/> (as Codex reports it), so it is
/// not added to <see cref="Total"/>.
/// </summary>
public sealed record TokenUsage(long Input, long Output, long CacheRead, long CacheCreation, long Reasoning)
{
    public static readonly TokenUsage Zero = new(0, 0, 0, 0, 0);

    public long Input { get; } = NotNegative(Input);
    public long Output { get; } = NotNegative(Output);
    public long CacheRead { get; } = NotNegative(CacheRead);
    public long CacheCreation { get; } = NotNegative(CacheCreation);
    public long Reasoning { get; } = NotNegative(Reasoning);

    public long Total => Input + Output + CacheRead + CacheCreation;

    public TokenUsage Add(TokenUsage other) => new(
        Input + other.Input,
        Output + other.Output,
        CacheRead + other.CacheRead,
        CacheCreation + other.CacheCreation,
        Reasoning + other.Reasoning);

    private static long NotNegative(long value) =>
        value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value), value, "Token counts cannot be negative.");
}
