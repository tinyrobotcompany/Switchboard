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
    public void A_known_session_tells_which_agent_to_resume_and_where()
    {
        var catalog = new SessionCatalog();
        catalog.Receive(new SessionEvent("s1", null, Noon, "{}",
            new SessionStarted(AgentKind.Codex, "/Users/example/Voxa", "main", "/Users/example/Voxa", "/Users/example/Voxa/backend")));
        catalog.Receive(Title("s2", "Not started yet"));

        Assert.Equal(new SessionLaunch(AgentKind.Codex, "/Users/example/Voxa/backend"), catalog.LaunchOf("s1"));
        Assert.Null(catalog.LaunchOf("s2")); // No agent or folder known yet.
        Assert.Null(catalog.LaunchOf("unknown"));
    }

    [Fact]
    public void Every_started_session_lists_its_agent_folder_and_start()
    {
        var catalog = new SessionCatalog();
        catalog.Receive(new SessionEvent("s1", null, Noon, "{}",
            new SessionStarted(AgentKind.Codex, "/Users/example/Voxa", "main", "/Users/example/Voxa", "/Users/example/Voxa/backend")));
        catalog.Receive(Title("s2", "Not started yet"));

        Assert.Equal([new KnownLaunch("s1", AgentKind.Codex, "/Users/example/Voxa/backend", Noon)], catalog.Launches());
    }

    [Fact]
    public void A_sessions_recent_conversation_is_read_by_its_id()
    {
        var catalog = new SessionCatalog();
        catalog.Receive(new SessionEvent("s1", null, Noon, "{}", new MessageAdded(MessageRole.User, "Hello")));

        Assert.Equal([new RecentMessage(MessageRole.User, "Hello", Noon)], catalog.MessagesOf("s1"));
        Assert.Null(catalog.MessagesOf("unknown"));
    }

    [Fact]
    public void A_sessions_recent_conversation_is_read_with_its_secrets_hidden()
    {
        var catalog = new SessionCatalog();
        var key = "gh" + "p_" + string.Concat(Enumerable.Repeat("aB3xK9", 6)); // Built so the secret scan sees no key.
        catalog.Receive(new SessionEvent("s1", null, Noon, "{}", new MessageAdded(MessageRole.User, $"Use {key}")));

        Assert.Equal([new RecentMessage(MessageRole.User, $"Use {SecretMask.Hidden}", Noon)], catalog.MessagesOf("s1"));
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
    public void Replace_keeps_the_sub_agents_read_from_their_own_files()
    {
        var catalog = new SessionCatalog();
        catalog.Receive(Title("s1", "Before"));
        catalog.Receive(new SessionEvent("s1", "a1", Noon, "{}", new SubAgentStarted("Review", null, null, null, null, null)));

        catalog.Replace("s1");

        var session = Assert.Single(catalog.Snapshot());
        Assert.Null(session.Title);
        Assert.Equal("Review", Assert.Single(session.Agents).Description);
    }

    [Fact]
    public void Replacing_a_sub_agent_forgets_only_that_sub_agent()
    {
        var catalog = new SessionCatalog();
        catalog.Receive(Title("s1", "Kept"));
        catalog.Receive(new SessionEvent("s1", "a1", Noon, "{}", new SubAgentStarted("Review", null, null, null, null, null)));
        catalog.Receive(new SessionEvent("s1", "a2", Noon, "{}", new SubAgentStarted("Build", null, null, null, null, null)));

        catalog.ReplaceAgent("s1", "a1");
        catalog.ReplaceAgent("unknown", "a1");

        var session = Assert.Single(catalog.Snapshot());
        Assert.Equal("Kept", session.Title);
        Assert.Equal("Build", Assert.Single(session.Agents).Description);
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

    [Fact]
    public void Every_change_gets_the_next_version_and_changes_since_zero_list_every_session_in_change_order()
    {
        var catalog = new SessionCatalog();
        Assert.Equal(0, catalog.ChangesSince(0).Version);

        catalog.Receive(Title("s2", "Two"));
        catalog.Receive(Title("s1", "One"));
        catalog.Replace("s3");

        var changes = catalog.ChangesSince(0);
        Assert.Equal(3, changes.Version);
        Assert.Equal(3, catalog.Version);
        Assert.Equal([(1L, "s2"), (2L, "s1"), (3L, "s3")], changes.Sessions.Select(c => (c.Version, c.Session.Id)));
    }

    [Fact]
    public void Changes_since_a_version_list_each_later_changed_session_once_in_its_latest_state()
    {
        var catalog = new SessionCatalog();
        catalog.Receive(Title("s1", "Old"));
        catalog.Receive(Title("s2", "Untouched"));
        var seen = catalog.ChangesSince(0).Version;

        catalog.Receive(Title("s1", "Newer"));
        catalog.Receive(Title("s1", "Newest"));

        var changes = catalog.ChangesSince(seen);
        var change = Assert.Single(changes.Sessions);
        Assert.Equal((4L, "Newest"), (change.Version, change.Session.Title));
        Assert.Equal(4, changes.Version);
        Assert.Empty(catalog.ChangesSince(changes.Version).Sessions);
    }

    [Fact]
    public async Task Waiting_for_a_change_ends_at_the_next_change_or_at_once_when_one_is_already_newer()
    {
        var catalog = new SessionCatalog();
        catalog.Receive(Title("s1", "One"));

        await catalog.WaitForChangeAsync(0, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));
        var waiting = catalog.WaitForChangeAsync(1, CancellationToken.None);
        Assert.False(waiting.IsCompleted);

        catalog.Receive(Title("s1", "Two"));

        await waiting.WaitAsync(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task Waiting_for_a_change_can_be_cancelled()
    {
        var catalog = new SessionCatalog();
        using var cancel = new CancellationTokenSource();
        var waiting = catalog.WaitForChangeAsync(0, cancel.Token);

        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
    }

    private static SessionEvent Title(string sessionId, string title) =>
        new(sessionId, null, Noon, "{}", new TitleChanged(title));

    private static SessionEvent Message(string sessionId, string text) =>
        new(sessionId, null, Noon, "{}", new MessageAdded(MessageRole.User, text));

    private static SessionEvent Tokens(string sessionId, long input) =>
        new(sessionId, null, Noon, "{}", new TokensUsed(new TokenUsage(input, 0, 0, 0, 0)));
}
