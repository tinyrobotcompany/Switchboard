using Switchboard.Domain.Sessions;

namespace Switchboard.Application.Terminals;

/// <summary>
/// The terminals Switchboard runs agents in (PRD CTL-01, CTL-03, CTL-04; ADR-0002). They outlive Switchboard, so a
/// restarted Switchboard finds the earlier ones by listing.
/// </summary>
public interface ITerminalHost
{
    /// <summary>Starts the agent in a new detached terminal in <see cref="TerminalStart.ProjectDirectory"/>.</summary>
    /// <exception cref="ArgumentException">The project folder is not an existing absolute path, or contains a control character.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The size is outside 1 to 1000 columns or rows.</exception>
    Task<OwnedTerminal> StartAsync(TerminalStart start, CancellationToken cancellationToken);

    /// <summary>Every terminal Switchboard started that still exists, including ones from an earlier start.</summary>
    Task<IReadOnlyList<OwnedTerminal>> ListAsync(CancellationToken cancellationToken);

    /// <summary>Ends the terminal and its agent. False when no terminal has that id. Asking Simon first is the caller's job.</summary>
    Task<bool> StopAsync(string id, CancellationToken cancellationToken);
}

/// <summary>What to start: which agent, in which project folder, at which terminal size.</summary>
public sealed record TerminalStart(AgentKind Agent, string ProjectDirectory, int Columns, int Rows);

/// <summary>
/// A terminal Switchboard started. <see cref="Exited"/> is true once the agent has ended; the terminal then stays
/// open until Simon stops it (the interim rule of issue #24).
/// </summary>
public sealed record OwnedTerminal(string Id, AgentKind Agent, string ProjectDirectory, DateTimeOffset StartedAt, bool Exited);
