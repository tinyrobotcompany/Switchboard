using Switchboard.Domain.Sessions;

namespace Switchboard.Application.Terminals;

/// <summary>
/// What the agent's screen waits on Simon for, and its kind: an approval it asks for (a permission prompt, or a workflow
/// launch prompt, never confused with each other), a question it asks him, or the Large workflow notice (issue #49).
/// </summary>
public sealed record ScreenDialog(string? Question, AttentionKind Kind);
