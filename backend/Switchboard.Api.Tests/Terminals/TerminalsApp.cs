using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Switchboard.Api.Tests.Security;
using Switchboard.Application.Sessions;
using Switchboard.Application.Terminals;

namespace Switchboard.Api.Tests.Terminals;

/// <summary>The Switchboard test host with the terminal host, and optionally the older sessions, replaced by fakes.</summary>
internal sealed class TerminalsApp(SwitchboardFactory factory, ITerminalHost terminals, IOlderSessions? older = null, Action<IServiceCollection>? more = null) : IDisposable
{
    private readonly WebApplicationFactory<Program> app = factory.WithWebHostBuilder(
        builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton(terminals);
            more?.Invoke(services);
            if (older is not null)
            {
                services.AddSingleton(older);
            }
        }));

    /// <summary>A service of this host.</summary>
    public T Get<T>()
        where T : notnull => app.Services.GetRequiredService<T>();

    public TerminalInputGate Input => app.Services.GetRequiredService<TerminalInputGate>();

    public TestServer Server => app.Server;

    /// <summary>The sessions this host shows, which a test fills as the log follower would.</summary>
    public SessionCatalog Sessions => app.Services.GetRequiredService<SessionCatalog>();

    public HttpClient CreateLocalClient() => app.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri($"http://127.0.0.1:{SwitchboardFactory.Port}"),
        HandleCookies = false,
    });

    /// <summary>Signs in with this start's token, read from the state directory this host writes.</summary>
    public async Task<string> SignInAsync(HttpClient client)
    {
        _ = app.Server;
        using var response = await SwitchboardFactory.PostSessionAsync(client, File.ReadAllText(factory.TokenPath));
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var pair = Assert.Single(response.Headers.GetValues("Set-Cookie")).Split(';')[0];
        return pair[(SwitchboardFactory.CookieName.Length + 1)..];
    }

    public void Dispose() => app.Dispose();
}
