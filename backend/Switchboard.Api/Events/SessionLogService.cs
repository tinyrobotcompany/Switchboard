using Microsoft.Extensions.Options;
using Switchboard.Application.Sessions;
using Switchboard.Infrastructure.Logs;

namespace Switchboard.Api.Events;

/// <summary>
/// Runs the <see cref="SessionLogFollower"/> for the life of the server, feeding the <see cref="SessionCatalog"/>.
/// Start-up waits for the first read, so the first snapshot already holds the recent sessions. A file the
/// follower gives up on is logged by path and exception type only, never with its content (PRD SEC-05). Older
/// sessions load from it on request (issue #72).
/// </summary>
internal sealed partial class SessionLogService(
    IOptions<SessionLogFollowerOptions> options, SessionCatalog catalog, ILogger<SessionLogService> logger) : IHostedService, IAsyncDisposable, IOlderSessions
{
    private SessionLogFollower? follower;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        follower = new SessionLogFollower(options.Value, catalog, fault => StoppedReading(logger, fault.Path, fault.ExceptionType));
        return follower.StartAsync(cancellationToken);
    }

    public async Task StopAsync(CancellationToken cancellationToken) => await DisposeAsync();

    public int Remaining => follower?.Remaining ?? 0;

    public Task<OlderSessionsPage> LoadAsync(int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        return follower?.LoadAsync(count, cancellationToken) ?? Task.FromResult(new OlderSessionsPage(0, 0));
    }

    public async ValueTask DisposeAsync()
    {
        if (follower is not null)
        {
            await follower.DisposeAsync();
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Stopped reading session log {Path} after an unexpected {ExceptionType}.")]
    private static partial void StoppedReading(ILogger logger, string path, string exceptionType);
}
