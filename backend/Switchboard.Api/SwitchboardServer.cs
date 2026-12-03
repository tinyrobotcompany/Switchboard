using System.Net;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Options;
using Switchboard.Api.Security;

namespace Switchboard.Api;

/// <summary>Composes the local server: loopback-only Kestrel, the per-start secrets and the request guard (ADR-0004).</summary>
public static class SwitchboardServer
{
    private static readonly IConfiguration NoKestrelEndpoints = new ConfigurationBuilder().Build();

    public static WebApplication Create(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        // Endpoints come only from ListenOnLoopback: never --urls, ASPNETCORE_URLS or Kestrel:Endpoints.
        builder.WebHost.PreferHostingUrls(false);
        builder.Services.AddOptions<LocalServerOptions>()
            .BindConfiguration(LocalServerOptions.Section)
            .Validate(options => options.HasValidPort, "Switchboard:Port must be between 1 and 65535.");
        builder.Services.AddOptions<KestrelServerOptions>()
            .Configure<IOptions<LocalServerOptions>>((kestrel, local) => ListenOnLoopback(kestrel, local.Value.Port));
        builder.Services.AddSingleton(services => PublishNewSecrets(services.GetRequiredService<IOptions<LocalServerOptions>>().Value));

        var app = builder.Build();

        // Make the secrets and write the token now, at start, not on the first request.
        app.Services.GetRequiredService<StartupSecrets>();

        app.UseMiddleware<LocalRequestGuard>();
        app.MapGet("/api/health", () => TypedResults.Ok(new { status = "ok" }));
        app.MapSessionExchange();
        return app;
    }

    private static void ListenOnLoopback(KestrelServerOptions kestrel, int port)
    {
        kestrel.Configure(NoKestrelEndpoints, reloadOnChange: false);
        kestrel.Listen(IPAddress.Loopback, port);
    }

    private static StartupSecrets PublishNewSecrets(LocalServerOptions options)
    {
        var secrets = StartupSecrets.Create();
        TokenFile.Write(options.StateDirectory, secrets.Token);
        return secrets;
    }
}
