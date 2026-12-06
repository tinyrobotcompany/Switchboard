using System.Net;
using System.Net.WebSockets;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Switchboard.Api.Tests.Security;
using Switchboard.Application.Terminals;

namespace Switchboard.Api.Tests.Terminals;

/// <summary>
/// SWB-061 (#44): <c>/api/terminals/{id}/socket</c> carries a live terminal over a WebSocket (PRD CTL-02), behind the
/// ADR-0004 checks: session cookie, exact Origin, and only terminals Switchboard started.
/// </summary>
public sealed class TerminalSocketTests : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    private readonly FakeTerminalHost terminals = new();
    private readonly SwitchboardFactory factory = new();
    private readonly WebApplicationFactoryWithTerminals app;

    public TerminalSocketTests() => app = new WebApplicationFactoryWithTerminals(factory, terminals);

    public void Dispose()
    {
        app.Dispose();
        factory.Dispose();
    }

    [Fact]
    public async Task The_first_message_is_the_screen_then_the_terminal_output_follows()
    {
        using var socket = await ConnectAsync(FakeTerminalHost.KnownId);

        Assert.Equal("SCREEN", await ReceiveTextAsync(socket));
        terminals.Terminal.Write("hello \u001b[31mred"u8);
        Assert.Equal("hello \u001b[31mred", await ReceiveTextAsync(socket));
    }

    [Fact]
    public async Task A_binary_message_is_typed_into_the_terminal_exactly_even_when_sent_in_parts()
    {
        using var socket = await ConnectAsync(FakeTerminalHost.KnownId);
        await ReceiveTextAsync(socket);

        await socket.SendAsync("echo h"u8.ToArray(), WebSocketMessageType.Binary, endOfMessage: false, CancellationToken.None);
        await socket.SendAsync("é\r"u8.ToArray(), WebSocketMessageType.Binary, endOfMessage: true, CancellationToken.None);

        Assert.Equal("echo hé\r"u8.ToArray(), await terminals.Terminal.NextKeysAsync());
    }

    [Fact]
    public async Task A_resize_message_resizes_the_terminal()
    {
        using var socket = await ConnectAsync(FakeTerminalHost.KnownId);
        await ReceiveTextAsync(socket);

        await SendTextAsync(socket, """{"type":"resize","columns":132,"rows":43}""");

        await terminals.Terminal.NextKeysAsync();
        Assert.Equal([(132, 43)], terminals.Terminal.Resizes);
    }

    [Theory]
    [InlineData("""{"type":"paste","text":"rm -rf ~"}""")]
    [InlineData("""{"type":"resize","columns":"wide","rows":43}""")]
    [InlineData("""{"type":"resize","columns":0,"rows":43}""")]
    [InlineData("not json")]
    public async Task Any_other_text_message_closes_the_socket_and_types_nothing(string message)
    {
        using var socket = await ConnectAsync(FakeTerminalHost.KnownId);
        await ReceiveTextAsync(socket);

        await SendTextAsync(socket, message);

        Assert.Equal(WebSocketCloseStatus.InvalidPayloadData, await ReceiveCloseAsync(socket));
        Assert.Empty(terminals.Terminal.Typed);
        Assert.Empty(terminals.Terminal.Resizes);
    }

    [Fact]
    public async Task A_message_over_64_KiB_closes_the_socket_and_types_nothing()
    {
        using var socket = await ConnectAsync(FakeTerminalHost.KnownId);
        await ReceiveTextAsync(socket);

        await socket.SendAsync(new byte[(64 * 1024) + 1], WebSocketMessageType.Binary, endOfMessage: true, CancellationToken.None);

        Assert.Equal(WebSocketCloseStatus.MessageTooBig, await ReceiveCloseAsync(socket));
        Assert.Empty(terminals.Terminal.Typed);
    }

    [Fact]
    public async Task Input_the_terminal_does_not_accept_closes_the_socket_with_an_error()
    {
        terminals.Terminal.RefuseInput = true;
        using var socket = await ConnectAsync(FakeTerminalHost.KnownId);
        await ReceiveTextAsync(socket);

        await socket.SendAsync("ls\r"u8.ToArray(), WebSocketMessageType.Binary, endOfMessage: true, CancellationToken.None);

        Assert.Equal(WebSocketCloseStatus.InternalServerError, await ReceiveCloseAsync(socket));
        Assert.Equal("The terminal did not accept the input.", socket.CloseStatusDescription);
    }

    [Fact]
    public async Task When_the_terminal_ends_the_socket_closes_normally()
    {
        using var socket = await ConnectAsync(FakeTerminalHost.KnownId);
        await ReceiveTextAsync(socket);

        terminals.Terminal.End();

        Assert.Equal(WebSocketCloseStatus.NormalClosure, await ReceiveCloseAsync(socket));
        Assert.Equal("The terminal ended.", socket.CloseStatusDescription);
    }

    [Fact]
    public async Task Closing_the_socket_closes_the_view_of_the_terminal()
    {
        using var socket = await ConnectAsync(FakeTerminalHost.KnownId);
        await ReceiveTextAsync(socket);

        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None);

        await terminals.Terminal.Closed.WaitAsync(Patience);
    }

    [Fact]
    public async Task A_terminal_Switchboard_did_not_start_is_not_found()
    {
        var refused = await Assert.ThrowsAnyAsync<Exception>(() => ConnectAsync("11111111-1111-1111-1111-111111111111"));

        Assert.Contains("404", refused.Message, StringComparison.Ordinal);
        Assert.Equal(["11111111-1111-1111-1111-111111111111"], terminals.AttachRequests);
    }

    [Fact]
    public async Task The_upgrade_needs_the_session_cookie()
    {
        var refused = await Assert.ThrowsAnyAsync<Exception>(() => ConnectAsync(FakeTerminalHost.KnownId, signIn: false));

        Assert.Contains("401", refused.Message, StringComparison.Ordinal);
        Assert.Empty(terminals.AttachRequests);
    }

    [Theory]
    [InlineData("http://evil.example")]
    [InlineData(null)]
    public async Task The_upgrade_needs_Switchboards_own_origin(string? origin)
    {
        var refused = await Assert.ThrowsAnyAsync<Exception>(() => ConnectAsync(FakeTerminalHost.KnownId, origin: origin));

        Assert.Contains("403", refused.Message, StringComparison.Ordinal);
        Assert.Empty(terminals.AttachRequests);
    }

    [Fact]
    public async Task A_plain_request_to_the_socket_is_refused()
    {
        using var client = app.CreateLocalClient();
        var secret = await app.SignInAsync(client);

        using var response = await client.SendAsync(SwitchboardFactory.WithCookie(
            new HttpRequestMessage(HttpMethod.Get, $"/api/terminals/{FakeTerminalHost.KnownId}/socket"), secret));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(terminals.AttachRequests);
    }

    private const string OwnOrigin = "Switchboard's own origin";

    private async Task<WebSocket> ConnectAsync(string id, bool signIn = true, string? origin = OwnOrigin)
    {
        string? secret = null;
        if (signIn)
        {
            using var client = app.CreateLocalClient();
            secret = await app.SignInAsync(client);
        }

        var sockets = app.Server.CreateWebSocketClient();
        sockets.ConfigureRequest = request =>
        {
            if (origin is not null)
            {
                request.Headers.Origin = origin == OwnOrigin ? SwitchboardFactory.LocalOrigin : origin;
            }

            if (secret is not null)
            {
                request.Headers.Cookie = $"{SwitchboardFactory.CookieName}={secret}";
            }
        };
        return await sockets.ConnectAsync(new Uri($"ws://127.0.0.1:{SwitchboardFactory.Port}/api/terminals/{id}/socket"), CancellationToken.None);
    }

    private static Task SendTextAsync(WebSocket socket, string text) =>
        socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, endOfMessage: true, CancellationToken.None);

    internal static async Task<string> ReceiveTextAsync(WebSocket socket)
    {
        using var timeout = new CancellationTokenSource(Patience);
        var buffer = new byte[64 * 1024];
        var message = new MemoryStream();
        WebSocketReceiveResult result;
        do
        {
            result = await socket.ReceiveAsync(buffer, timeout.Token);
            Assert.Equal(WebSocketMessageType.Binary, result.MessageType);
            message.Write(buffer, 0, result.Count);
        }
        while (!result.EndOfMessage);

        return Encoding.UTF8.GetString(message.ToArray());
    }

    private static async Task<WebSocketCloseStatus?> ReceiveCloseAsync(WebSocket socket)
    {
        using var timeout = new CancellationTokenSource(Patience);
        var buffer = new byte[1024];
        while (true)
        {
            var result = await socket.ReceiveAsync(buffer, timeout.Token);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                return result.CloseStatus;
            }
        }
    }

    /// <summary>The Switchboard test host with the terminal host replaced by <see cref="FakeTerminalHost"/>.</summary>
    private sealed class WebApplicationFactoryWithTerminals(SwitchboardFactory factory, ITerminalHost terminals) : IDisposable
    {
        private readonly Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> app = factory.WithWebHostBuilder(
            builder => builder.ConfigureTestServices(services => services.AddSingleton(terminals)));

        public TestServer Server => app.Server;

        public HttpClient CreateLocalClient() => app.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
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
}
