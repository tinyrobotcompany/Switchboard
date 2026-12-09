using Switchboard.Application.Updates;

namespace Switchboard.Api.Updates;

/// <summary>Where the start-up notice is written: the terminal that ran <c>switchboard</c>, or a test's writer.</summary>
public sealed record UpdateTerminal(TextWriter Writer);

/// <summary>
/// Asks for the latest release as Switchboard starts, so each run of <c>switchboard</c> learns of a new release, and
/// writes one line to its terminal when one exists (Simon, 2026-12-09). The page then gets the same answer.
/// </summary>
internal sealed class UpdateAnnouncer(UpdateChecker checker, UpdateTerminal terminal) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (UpdateAnnouncement.For(await checker.StatusAsync(stoppingToken)) is { } line)
        {
            await terminal.Writer.WriteLineAsync(line);
        }
    }
}
