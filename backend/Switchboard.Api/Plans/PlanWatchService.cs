using Microsoft.Extensions.Options;
using Switchboard.Api.Security;
using Switchboard.Application.Plans;
using Switchboard.Infrastructure.Plans;

namespace Switchboard.Api.Plans;

/// <summary>
/// Runs the <see cref="PlanWatcher"/> for the life of the server, feeding the <see cref="PlanCatalog"/>. Start-up waits
/// for the first read, so the first answer already lists the plans. A refused plan file is logged by plan id and
/// reason only, never with its content (PSEC-05).
/// </summary>
internal sealed partial class PlanWatchService(
    IOptions<LocalServerOptions> server, PlanCatalog catalog, ILogger<PlanWatchService> logger) : IHostedService, IAsyncDisposable
{
    private PlanWatcher? watcher;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        watcher = new PlanWatcher(new PlanWatcherOptions { StateDirectory = server.Value.StateDirectory }, catalog, refusal => Refused(logger, refusal.Id, refusal.Reason));
        return watcher.StartAsync(cancellationToken);
    }

    public async Task StopAsync(CancellationToken cancellationToken) => await DisposeAsync();

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref watcher, null) is { } running)
        {
            await running.DisposeAsync();
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Plan {PlanId}: plan.json was refused ({Reason}); its last good state is kept.")]
    private static partial void Refused(ILogger logger, string planId, string reason);
}
