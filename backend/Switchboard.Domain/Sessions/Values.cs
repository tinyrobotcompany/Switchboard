namespace Switchboard.Domain.Sessions;

public sealed record LastMessage(MessageRole Role, string Text);

public sealed record CurrentTool(string Name, string Summary);

public sealed record Attention(AttentionKind Kind, string? Detail);

public sealed record ReportField(string Name, string Value);

/// <summary>A return-format report. <see cref="AgentId"/> is null when the main session wrote it.</summary>
public sealed record Report(string? AgentId, DateTimeOffset? Timestamp, IReadOnlyList<ReportField> Fields);

public sealed record PullRequest(int Number, string Url);

public sealed record UnrecognisedEntry(string? AgentId, DateTimeOffset? Timestamp, string Reason, string Raw);
