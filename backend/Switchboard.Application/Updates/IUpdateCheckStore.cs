namespace Switchboard.Application.Updates;

/// <summary>When the feed was last asked and what it said, kept across restarts so the once-a-day limit holds.</summary>
public interface IUpdateCheckStore
{
    /// <summary>The last check, or null when there is none or it cannot be read.</summary>
    UpdateCheckRecord? Read();

    void Write(UpdateCheckRecord record);
}

/// <summary>A check: when it was made, and the latest release known then (null when none was ever read).</summary>
public sealed record UpdateCheckRecord(DateTimeOffset CheckedAt, string? Latest);
