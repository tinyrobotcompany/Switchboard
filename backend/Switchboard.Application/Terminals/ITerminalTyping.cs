namespace Switchboard.Application.Terminals;

/// <summary>Types one line into a terminal Switchboard runs, then Enter (ADR-0011: the planner's fixed notice line).</summary>
public interface ITerminalTyping
{
    /// <summary>
    /// Types <paramref name="line"/> exactly as it is, then Enter. False when Switchboard runs no terminal with that id.
    /// </summary>
    /// <exception cref="ArgumentException">The line is empty or contains a control character.</exception>
    Task<bool> TypeLineAsync(string id, string line, CancellationToken cancellationToken);
}
