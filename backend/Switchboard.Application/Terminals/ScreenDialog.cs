namespace Switchboard.Application.Terminals;

/// <summary>
/// A dialog on the agent's screen that waits for Simon: an approval it asks for (Approval), or a question it asks him.
/// </summary>
public sealed record ScreenDialog(string? Question, bool Approval);
