namespace Switchboard.Application.Updates;

/// <summary>
/// The line the terminal that runs <c>switchboard</c> shows when a newer release exists (Simon, 2026-12-09), so it is
/// seen even before the page opens.
/// </summary>
public static class UpdateAnnouncement
{
    public static string? For(UpdateStatus status) => status.Available
        ? $"Switchboard {status.Latest} is available (you have {status.Current}): brew update && brew upgrade switchboard"
        : null;
}
