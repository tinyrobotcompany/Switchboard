using Microsoft.Extensions.Options;
using Switchboard.Api.Security;
using Switchboard.Application.Updates;
using Switchboard.Infrastructure.Updates;

namespace Switchboard.Api.Updates;

/// <summary>
/// The update notice (Simon, 2026-12-09): <c>GET /api/update</c> says whether a newer release exists. The page asks
/// here; this server asks GitHub as it starts, then at most once a day (ADR-0004 rule 8). The guard has already checked
/// the session cookie.
/// </summary>
public static class UpdateEndpoints
{
    private const string Releases = "https://github.com/tinyrobotcompany/Switchboard/releases/tag/v";

    public static void AddUpdateCheck(this IServiceCollection services)
    {
        services.AddSingleton<IReleaseFeed>(provider => new GitHubReleaseFeed(
            new HttpClient { Timeout = TimeSpan.FromSeconds(10) },
            InstalledVersion(provider) ?? new ReleaseVersion(0, 0, 0)));
        services.AddSingleton(provider => new UpdateChecker(
            InstalledVersion(provider),
            provider.GetRequiredService<IReleaseFeed>(),
            new UpdateCheckFile(provider.GetRequiredService<IOptions<LocalServerOptions>>().Value.StateDirectory),
            TimeProvider.System));
        services.AddSingleton(new UpdateTerminal(Console.Out));
        services.AddHostedService<UpdateAnnouncer>();
    }

    public static void MapUpdates(this WebApplication app) =>
        app.MapGet("/api/update", async (
            UpdateChecker checker, IOptions<LocalServerOptions> options, HttpResponse response, CancellationToken cancellationToken) =>
        {
            response.Headers.CacheControl = "no-store"; // Each hourly ask must reach this server.
            var status = await checker.StatusAsync(cancellationToken);
            var releaseUrl = status.Available ? Releases + status.Latest : null;
            var installCommand = status.Available ? UpdateAnnouncement.InstallCommand(options.Value.Installer) : null;
            return TypedResults.Ok(new { current = status.Current, latest = status.Latest, available = status.Available, releaseUrl, installCommand });
        });

    /// <summary>The installed version, or null when run from source or with the check turned off.</summary>
    private static ReleaseVersion? InstalledVersion(IServiceProvider provider)
    {
        var options = provider.GetRequiredService<IOptions<LocalServerOptions>>().Value;
        return options.UpdateCheck && ReleaseVersion.TryParse(options.Version, out var version) ? version : null;
    }
}
