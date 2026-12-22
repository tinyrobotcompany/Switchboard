using System.Net;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Options;
using Switchboard.Api.Events;
using Switchboard.Api.Factory;
using Switchboard.Api.Plans;
using Switchboard.Api.Security;
using Switchboard.Api.Terminals;
using Switchboard.Api.Ui;
using Switchboard.Api.Updates;
using Switchboard.Application.Plans;
using Switchboard.Application.Sessions;
using Switchboard.Application.Terminals;
using Switchboard.Infrastructure.Logs;
using Switchboard.Infrastructure.Terminals;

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
        builder.Services.AddSingleton(_ => StartupSecrets.Create());
        builder.Services.AddOptions<SessionLogFollowerOptions>().BindConfiguration("Switchboard:Logs");
        builder.Services.AddSingleton<SessionCatalog>();
        builder.Services.AddSingleton<SessionEventStream>();
        builder.Services.AddSingleton<SessionLogService>();
        builder.Services.AddHostedService(services => services.GetRequiredService<SessionLogService>()); // Reads recent logs before the server answers.
        builder.Services.AddSingleton<IOlderSessions>(services => services.GetRequiredService<SessionLogService>());
        builder.Services.AddSingleton<PlanCatalog>();
        builder.Services.AddHostedService<PlanWatchService>(); // Reads the plans before the server answers (#168).
        builder.Services.AddHostedService<TokenPublisher>(); // Writes the token once the server is listening.
        builder.Services.AddUpdateCheck();
        builder.Services.AddFactory(); // The factory board reads GitHub through gh (ADR-0016).
        // Agents run on Switchboard's own tmux server (ADR-0002); tests point it at a throwaway socket.
        builder.Services.AddSingleton<ITerminalHost>(_ => new TmuxTerminalHost(new TmuxOptions
        {
            Socket = builder.Configuration["Switchboard:Tmux:Socket"] ?? new TmuxOptions().Socket,
        }));

        builder.Services.AddSingleton<TerminalInputGate>();
        builder.Services.AddSingleton<BackgroundShellControl>();
        builder.Services.AddSingleton<PlannerNotices>();
        builder.Services.AddHostedService<PlannerNoticeService>(); // A planner not waiting gets its notice once it waits (#171).
        builder.Services.AddHostedService<ScreenApprovalService>(); // Approvals read from the agents' screens (ADR-0008).

        var app = builder.Build();
        var uiRoot = app.Services.GetRequiredService<IOptions<LocalServerOptions>>().Value.UiRoot;

        app.UseSecurityHeaders(uiRoot);
        app.UseMiddleware<LocalRequestGuard>();
        app.UseWebSockets();
        app.UseUiFiles(uiRoot);
        app.MapGet("/api/health", () => TypedResults.Ok(new { status = "ok" }));
        app.MapSessionExchange();
        app.MapGet("/api/events", (HttpContext context, SessionEventStream stream) => stream.RunAsync(context));
        app.MapOlderSessions();
        app.MapSessionMessages();
        app.MapTerminals();
        app.MapDrops();
        app.MapUpdates();
        app.MapPlans();
        app.MapPlanStart();
        app.MapPlanReplies();
        app.MapPlanKeeping();
        app.MapPlanConnect();
        app.MapFactory();
        return app;
    }

    private static void ListenOnLoopback(KestrelServerOptions kestrel, int port)
    {
        kestrel.Configure(NoKestrelEndpoints, reloadOnChange: false);
        kestrel.Listen(IPAddress.Loopback, port);
    }
}
