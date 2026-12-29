using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Switchboard.Api.Tests.Security;

namespace Switchboard.Api.Tests.Events;

/// <summary>
/// SWB-041 (#35): <c>GET /api/events</c> sends a snapshot, then each changed session, and resumes from
/// <c>Last-Event-ID</c> without losing or repeating a change. Logs are real files in temporary folders.
/// </summary>
public sealed class EventStreamTests : IDisposable
{
    private readonly SwitchboardFactory factory = new();

    public void Dispose() => factory.Dispose();

    [Fact]
    public async Task The_stream_needs_the_session_cookie()
    {
        using var client = factory.CreateLocalClient();

        using var response = await client.GetAsync("/api/events");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task The_first_event_is_a_snapshot_of_the_sessions_read_at_start()
    {
        var first = WriteClaudeLog(Title("Before start"));
        using var client = factory.CreateLocalClient();
        var secret = await factory.SignInAsync(client);

        await using var stream = await EventStreamClient.ConnectAsync(client, secret);
        var snapshot = await stream.NextAsync();

        Assert.Equal("text/event-stream", stream.Response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("snapshot", snapshot.Type);
        Assert.Matches("^[0-9a-f]{32}:[0-9]+$", snapshot.Id);
        var session = Assert.Single(JsonDocument.Parse(snapshot.Data).RootElement.EnumerateArray());
        Assert.Equal(first.SessionId, session.GetProperty("id").GetString());
        Assert.Equal("Before start", session.GetProperty("title").GetString());
    }

    [Fact]
    public async Task A_line_written_later_arrives_as_the_changed_session()
    {
        var log = WriteClaudeLog(Title("One"));
        using var client = factory.CreateLocalClient();
        var secret = await factory.SignInAsync(client);
        await using var stream = await EventStreamClient.ConnectAsync(client, secret);
        var snapshot = await stream.NextAsync();

        File.AppendAllText(log.Path, Title("Two") + "\n");

        var change = await stream.NextAsync();
        Assert.Equal("session", change.Type);
        Assert.True(Version(change.Id) > Version(snapshot.Id));
        Assert.Equal(Epoch(snapshot.Id), Epoch(change.Id));
        var session = JsonDocument.Parse(change.Data).RootElement;
        Assert.Equal(log.SessionId, session.GetProperty("id").GetString());
        Assert.Equal("Two", session.GetProperty("title").GetString());
    }

    [Fact]
    public async Task A_reconnect_with_the_last_id_gets_only_what_changed_meanwhile_once()
    {
        var quiet = WriteClaudeLog(Title("Quiet"));
        var busy = WriteClaudeLog(Title("Busy one"));
        using var client = factory.CreateLocalClient();
        var secret = await factory.SignInAsync(client);
        string lastId;
        await using (var stream = await EventStreamClient.ConnectAsync(client, secret))
        {
            lastId = (await stream.NextAsync()).Id;
        }

        File.AppendAllText(busy.Path, Title("Busy two") + "\n" + Title("Busy three") + "\n");
        await WaitUntilReadAsync(client, secret, "Busy three");

        await using var resumed = await EventStreamClient.ConnectAsync(client, secret, lastId);
        var change = await resumed.NextAsync();
        Assert.Equal("session", change.Type);
        var session = JsonDocument.Parse(change.Data).RootElement;
        Assert.Equal(busy.SessionId, session.GetProperty("id").GetString());
        Assert.Equal("Busy three", session.GetProperty("title").GetString());
        Assert.NotEqual(quiet.SessionId, busy.SessionId);
        Assert.True(await resumed.StaysQuietAsync(TimeSpan.FromSeconds(1.5)));
    }

    [Theory]
    [InlineData("00000000000000000000000000000000:1")] // An earlier start of the server.
    [InlineData("not an id")]
    public async Task A_last_id_from_another_start_or_unreadable_gets_a_fresh_snapshot(string lastId)
    {
        WriteClaudeLog(Title("Present"));
        using var client = factory.CreateLocalClient();
        var secret = await factory.SignInAsync(client);

        await using var stream = await EventStreamClient.ConnectAsync(client, secret, lastId);

        Assert.Equal("snapshot", (await stream.NextAsync()).Type);
    }

    [Fact]
    public async Task A_last_id_ahead_of_this_start_gets_a_fresh_snapshot()
    {
        using var client = factory.CreateLocalClient();
        var secret = await factory.SignInAsync(client);
        string epoch;
        await using (var stream = await EventStreamClient.ConnectAsync(client, secret))
        {
            epoch = Epoch((await stream.NextAsync()).Id);
        }

        await using var resumed = await EventStreamClient.ConnectAsync(client, secret, $"{epoch}:999");

        Assert.Equal("snapshot", (await resumed.NextAsync()).Type);
    }

    [Fact]
    [Trait("Category", "Performance")] // TT1: CI only.
    public async Task Changes_reach_the_stream_within_a_second_at_the_95th_percentile()
    {
        var log = WriteClaudeLog(Title("Start"));
        using var client = factory.CreateLocalClient();
        var secret = await factory.SignInAsync(client);
        await using var stream = await EventStreamClient.ConnectAsync(client, secret);
        await stream.NextAsync();

        var delays = new List<TimeSpan>();
        for (var i = 0; i < 20; i++)
        {
            var clock = Stopwatch.StartNew();
            File.AppendAllText(log.Path, Title($"Title {i}") + "\n");
            ServerSentEvent change;
            do
            {
                change = await stream.NextAsync();
            }
            while (JsonDocument.Parse(change.Data).RootElement.GetProperty("title").GetString() != $"Title {i}");

            delays.Add(clock.Elapsed);
        }

        var p95 = delays.Order().ElementAt((int)Math.Ceiling(delays.Count * 0.95) - 1);
        Assert.True(p95 < TimeSpan.FromSeconds(1), $"p95 was {p95.TotalMilliseconds} ms");
    }

    private (string SessionId, string Path) WriteClaudeLog(string firstLine)
    {
        var sessionId = Guid.NewGuid().ToString();
        var path = Path.Combine(factory.ClaudeProjectsRoot, "-Users-example-demo", $"{sessionId}.jsonl");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, firstLine + "\n");
        return (sessionId, path);
    }

    /// <summary>Connects until a snapshot shows <paramref name="title"/>, so the follower has read the change.</summary>
    private static async Task WaitUntilReadAsync(HttpClient client, string secret, string title)
    {
        var deadline = Stopwatch.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(30))
        {
            await using var probe = await EventStreamClient.ConnectAsync(client, secret);
            if ((await probe.NextAsync()).Data.Contains($"\"title\":\"{title}\"", StringComparison.Ordinal))
            {
                return;
            }

            await Task.Delay(100);
        }

        throw new TimeoutException($"The follower never read '{title}'.");
    }

    private static string Title(string title) => $"{{\"type\":\"ai-title\",\"aiTitle\":\"{title}\"}}";

    private static string Epoch(string id) => id.Split(':')[0];

    private static long Version(string id) => long.Parse(id.Split(':')[1], System.Globalization.CultureInfo.InvariantCulture);
}
