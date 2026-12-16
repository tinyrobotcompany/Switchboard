using Switchboard.Application.Plans;

namespace Switchboard.Api.Plans;

/// <summary>Gives a planner that was not waiting its notice line once it waits (ADR-0011), checking twice a second.</summary>
internal sealed class PlannerNoticeService(PlannerNotices notices, ILogger<PlannerNoticeService> logger) : BackgroundService
{
    private static readonly TimeSpan Every = TimeSpan.FromMilliseconds(500);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Every);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await notices.FlushAsync(stoppingToken);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Failed(logger, error.GetType().Name); // Kept pending: the next tick tries again.
            }
        }
    }

    private static void Failed(ILogger logger, string kind) => logger.LogWarning("A planner notice could not be sent ({Kind}); it is tried again.", kind);
}
