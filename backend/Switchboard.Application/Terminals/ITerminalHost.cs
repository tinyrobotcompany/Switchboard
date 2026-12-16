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

    /// <summary>
    /// Keeps <paramref name="sessionId"/> as the session the terminal runs, so it is listed with it from then on, also
    /// after a restart. False when no terminal has that id.
    /// </summary>
    /// <exception cref="ArgumentException">The session id is not a UUID.</exception>
    Task<bool> RecordSessionAsync(string id, string sessionId, CancellationToken cancellationToken);

    /// <summary>Ends the terminal and its agent. False when no terminal has that id. Asking Simon first is the caller's job.</summary>
    Task<bool> StopAsync(string id, CancellationToken cancellationToken);

    /// <summary>
    /// Opens a live view of the terminal (PRD CTL-02). Null when Switchboard did not start a terminal with that id, so
    /// nothing else can be typed into (ADR-0004 §7). Closing the view leaves the agent running.
    /// </summary>
    Task<ITerminalConnection?> AttachAsync(string id, CancellationToken cancellationToken);
}

/// <summary>A live view of one terminal: its current screen, then its output, and the keys typed into it.</summary>
public interface ITerminalConnection : IAsyncDisposable
{
    /// <summary>The screen as it was when the view opened, drawn on a cleared terminal with the cursor in place.</summary>
    ReadOnlyMemory<byte> Screen { get; }

    /// <summary>Everything the terminal writes after <see cref="Screen"/>, until the terminal ends or the view closes.</summary>
    IAsyncEnumerable<ReadOnlyMemory<byte>> ReadOutputAsync(CancellationToken cancellationToken);

    /// <summary>Types the bytes into the terminal exactly as they are; no character is interpreted on the way.</summary>
    Task SendAsync(ReadOnlyMemory<byte> keys, CancellationToken cancellationToken);

    /// <exception cref="ArgumentOutOfRangeException">The size is outside 1 to 1000 columns or rows.</exception>
    Task ResizeAsync(int columns, int rows, CancellationToken cancellationToken);
}

/// <summary>
/// What to start: which agent, in which project folder, at which terminal size; with <see cref="Resume"/>, the agent
/// continues that earlier session (a session id) instead of starting a new one.
/// </summary>
/// <param name="Id">The terminal's id, when the caller must know it before the start (a planner's plan records it).</param>
/// <param name="FirstMessage">A first message the agent starts with, given as one argument (a planner's fixed one).</param>
public sealed record TerminalStart(
    AgentKind Agent, string ProjectDirectory, int Columns, int Rows, string? Resume = null, string? Id = null, string? FirstMessage = null);

/// <summary>
/// A terminal Switchboard started. It closes as soon as its agent ends (Simon's decision on issue #24, 2026-12-06),
/// so every listed terminal has its agent running. <see cref="SessionId"/> is the session it runs, when known: one
/// Switchboard chose (Claude Code) or resumed; a new Codex session is only known once its log appears.
/// </summary>
public sealed record OwnedTerminal(string Id, AgentKind Agent, string ProjectDirectory, DateTimeOffset StartedAt, string? SessionId = null);

/// <summary>The terminal host failed, for example its terminal program refused a command or did not answer in time.</summary>
public class TerminalHostException(string message) : Exception(message);
