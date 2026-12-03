using Microsoft.Extensions.Options;

namespace Switchboard.Api.Security;

/// <summary>
/// Writes this start's token to the state directory once the server is listening (ADR-0004 §2). A start that
/// fails, for example because another Switchboard holds the port, leaves the running server's token in place.
/// </summary>
internal sealed class TokenPublisher(StartupSecrets secrets, IOptions<LocalServerOptions> options) : IHostedLifecycleService
{
    public Task StartedAsync(CancellationToken cancellationToken)
    {
        TokenFile.Write(options.Value.StateDirectory, secrets.Token);
        return Task.CompletedTask;
    }

    public Task StartingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
