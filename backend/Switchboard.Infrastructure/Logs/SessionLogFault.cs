namespace Switchboard.Infrastructure.Logs;

/// <summary>
/// A log file the follower stopped reading because of an unexpected error. It names only the file and the
/// exception type, never a message, because a message could carry line content (PRD SEC-05).
/// </summary>
public sealed record SessionLogFault(string Path, string ExceptionType);
