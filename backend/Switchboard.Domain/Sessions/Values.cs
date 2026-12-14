namespace Switchboard.Domain.Sessions;

public sealed record LastMessage(MessageRole Role, string Text);

/// <summary>One message of a session's recent conversation, with when it was written when the log says (issue #39).</summary>
public sealed record RecentMessage(MessageRole Role, string Text, DateTimeOffset? At);

public sealed record CurrentTool(string Name, string Summary);

public sealed record Attention(AttentionKind Kind, string? Detail);

/// <summary>One report field. The value is kept word for word and may be empty.</summary>
public sealed record ReportField(string Name, string Value)
{
    public string Name { get; } = Guard.Text(Name, nameof(Name));
    public string Value { get; } = Guard.NotNull(Value, nameof(Value));
}

/// <summary>A return-format report. <see cref="AgentId"/> is null when the main session wrote it.</summary>
public sealed record Report(string? AgentId, DateTimeOffset? Timestamp, IReadOnlyList<ReportField> Fields)
{
    /// <summary>The report lacks some of the return format's fields (issue #33); what it has is kept as written.</summary>
    public bool Partial => ReturnFormat.IsPartial(Fields);
}

public sealed record PullRequest(int Number, string Url)
{
    /// <summary>Two URLs name the same PR when they differ only in letter case or a trailing slash.</summary>
    internal bool IsSameAs(string url) =>
        string.Equals(Url.TrimEnd('/'), url.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);
}

public sealed record UnrecognisedEntry(string? AgentId, DateTimeOffset? Timestamp, string Reason, string Raw);
