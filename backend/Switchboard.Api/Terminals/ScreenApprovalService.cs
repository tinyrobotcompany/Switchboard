using Switchboard.Application.Sessions;
using Switchboard.Application.Terminals;

namespace Switchboard.Api.Terminals;

/// <summary>
/// Checks the screens of the agents Switchboard runs for an approval every <see cref="Interval"/> (ADR-0008), so one
/// shows as Needs you within about half a second. Runs only when the terminal host can read screens. A failed check is
/// reported by its kind only (never screen text, PRD SEC-05) and the next one goes ahead.
/// </summary>
public sealed class ScreenApprovalService(ITerminalHost host, SessionCatalog sessions, ILogger<ScreenApprovalService> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(500);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (host is not ITerminalScreens screens)
        {
            return;
        }

        var approvals = new ScreenApprovals(host, screens, sessions);
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                await approvals.CheckAsync(stoppingToken);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                logger.LogWarning("Checking the agents' screens for approvals failed: {Kind}", e.GetType().Name);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
