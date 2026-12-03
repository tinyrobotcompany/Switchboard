using Switchboard.Application.Sessions;
using Switchboard.Domain.Sessions;

namespace Switchboard.Application.Tests.Sessions;

public sealed class SessionCatalogTests
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_new_catalog_has_no_sessions()
    {
        var catalog = new SessionCatalog();

        Assert.Empty(catalog.Snapshot());
    }

    [Fact]
    public void The_first_event_of_a_session_creates_it()
    {
        var catalog = new SessionCatalog();

        catalog.Receive(Title("s1", "First"));

        var session = Assert.Single(catalog.Snapshot());
        Assert.Equal("s1", session.Id);
        Assert.Equal("First", session.Title);
    }

    [Fact]
    public void Later_events_apply_to_the_same_session()
    {
        var catalog = new SessionCatalog();

        catalog.Receive(Title("s1", "First"));
        catalog.Receive(Message("s1", "hello"));

        var session = Assert.Single(catalog.Snapshot());
        Assert.Equal("First", session.Title);
        Assert.Equal("hello", session.LastMessage?.Text);
    }

    [Fact]
    public void Events_of_different_sessions_stay_apart_and_the_snapshot_is_ordered_by_id()
    {
        var catalog = new SessionCatalog();

        catalog.Receive(Title("s2", "Second"));
        catalog.Receive(Title("s1", "First"));

        Assert.Equal(["s1", "s2"], catalog.Snapshot().Select(s => s.Id));
        Assert.Equal(["First", "Second"], catalog.Snapshot().Select(s => s.Title));
    }

    [Fact]
    public void Replace_empties_a_known_session()
    {
        var catalog = new SessionCatalog();
        catalog.Receive(Title("s1", "Before"));

        catalog.Replace("s1");

        var session = Assert.Single(catalog.Snapshot());
        Assert.Equal("s1", session.Id);
        Assert.Null(session.Title);
        Assert.Null(session.LastActivityAt);
    }

    [Fact]
    public void Events_after_a_replace_build_the_session_again()
    {
        var catalog = new SessionCatalog();
        catalog.Receive(Message("s1", "old"));

        catalog.Replace("s1");
        catalog.Receive(Title("s1", "Rebuilt"));

        var session = Assert.Single(catalog.Snapshot());
        Assert.Equal("Rebuilt", session.Title);
        Assert.Null(session.LastMessage);
    }

    [Fact]
    public void Replace_of_an_unknown_session_adds_an_empty_one()
    {
        var catalog = new SessionCatalog();

        catalog.Replace("s1");

        Assert.Equal("s1", Assert.Single(catalog.Snapshot()).Id);
    }

    [Fact]
    public void A_snapshot_does_not_change_when_later_events_arrive()
    {
        var catalog = new SessionCatalog();
        catalog.Receive(Title("s1", "Before"));
        var before = catalog.Snapshot();

        catalog.Receive(Title("s1", "After"));
        catalog.Receive(Title("s2", "Other"));

        Assert.Equal("Before", Assert.Single(before).Title);
    }

    [Fact]
    public void Receive_and_replace_refuse_missing_values()
    {
        var catalog = new SessionCatalog();

        Assert.Throws<ArgumentNullException>(() => catalog.Receive(null!));
        Assert.Throws<ArgumentException>(() => catalog.Replace(" "));
    }

    [Fact]
    public async Task Concurrent_writers_and_readers_lose_no_events()
    {
        const int Writers = 8;
        const int EventsPerWriter = 500;
        var catalog = new SessionCatalog();
        using var stop = new CancellationTokenSource();

        var reader = Task.Run(() =>
        {
            var snapshots = 0;
            while (!stop.IsCancellationRequested)
            {
                _ = catalog.Snapshot();
                snapshots++;
            }

            return snapshots;
        });
        var writers = Enumerable.Range(0, Writers).Select(writer => Task.Run(() =>
        {
            for (var i = 0; i < EventsPerWriter; i++)
            {
                // Writers share two sessions, so every session sees concurrent writes.
                catalog.Receive(Tokens($"s{writer % 2}", 1));
            }
        }));
        await Task.WhenAll(writers);
        await stop.CancelAsync();
        Assert.True(await reader > 0);

        var sessions = catalog.Snapshot();
        Assert.Equal(2, sessions.Count);
        Assert.All(sessions, s => Assert.Equal(Writers / 2 * EventsPerWriter, s.Tokens.Input));
    }

    private static SessionEvent Title(string sessionId, string title) =>
        new(sessionId, null, Noon, "{}", new TitleChanged(title));

    private static SessionEvent Message(string sessionId, string text) =>
        new(sessionId, null, Noon, "{}", new MessageAdded(MessageRole.User, text));

    private static SessionEvent Tokens(string sessionId, long input) =>
        new(sessionId, null, Noon, "{}", new TokensUsed(new TokenUsage(input, 0, 0, 0, 0)));
}
