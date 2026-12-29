using System.Text.Json;
using Switchboard.Application.Sessions;
using Switchboard.Domain.Sessions;
using Switchboard.Infrastructure.Logs;

namespace Switchboard.Infrastructure.Tests.Logs;

public sealed class CodexSubAgentTests
{
    private const string Parent = "11111111-1111-1111-1111-111111111111";
    private const string Child = "22222222-2222-2222-2222-222222222222";
    private static string Line(string type, object payload, int second = 0) => JsonSerializer.Serialize(new
    {
        timestamp = $"2026-12-16T10:00:{second:00}Z", type, payload,
    }) + "\n";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Child_rollouts_feed_the_parent_graph_and_finish_without_changing_parent_activity(bool legacy)
    {
        using var tree = new LogTree();
        var catalog = new SessionCatalog();
        LogTree.Write(tree.CodexFile(Parent), Line("session_meta", new { cwd = "/example", source = "cli" }));
        object source = legacy
            ? new { subagent = new { thread_spawn = new { parent_thread_id = Parent, depth = 1 } } }
            : new { subagent = "review" };
        LogTree.Write(tree.CodexFile(Child),
            Line("session_meta", new { cwd = "/example", source, parent_thread_id = legacy ? null : Parent }) +
            Line("turn_context", new { model = "gpt-test" }, 1) +
            Line("response_item", new { type = "message", role = "user", content = new[] { new { type = "input_text", text = "Review the API" } } }, 2) +
            Line("response_item", new { type = "function_call", name = "exec_command", call_id = "c1", arguments = "{\"cmd\":\"dotnet test\"}" }, 3));
        await using var follower = new SessionLogFollower(new SessionLogFollowerOptions
        {
            ClaudeProjectsRoot = tree.ClaudeRoot, CodexSessionsRoot = tree.CodexRoot,
        }, catalog);
        await follower.StartAsync();
        var parent = Assert.Single(catalog.Snapshot());
        Assert.Equal(Parent, parent.Id);
        var child = Assert.Single(parent.Agents);
        Assert.Equal(Child, child.Id);
        Assert.Equal("Review the API", child.Description);
        Assert.Equal("gpt-test", child.Model);
        Assert.Equal("dotnet test", child.CurrentTool?.Summary);
        Assert.Null(parent.CurrentTool);
        LogTree.Append(tree.CodexFile(Child), Line("event_msg", new { type = "task_complete" }, 4));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (!catalog.Snapshot().Single().Agents.Single().Finished)
        {
            var version = catalog.Version;
            if (catalog.Snapshot().Single().Agents.Single().Finished) break;
            await catalog.WaitForChangeAsync(version, timeout.Token);
        }
        Assert.Null(catalog.Snapshot().Single().Agents.Single().CurrentTool);
    }

    [Fact]
    public void A_new_turn_reactivates_a_finished_child_before_its_first_tool()
    {
        var reader = new Switchboard.Infrastructure.Codex.CodexSubAgentReader(Parent, Child);
        var session = new Session(Parent);
        foreach (var e in reader.Read(Line("event_msg", new { type = "task_complete" }, 2))) session.Apply(e);
        foreach (var e in reader.Read(Line("event_msg", new { type = "task_started" }, 3))) session.Apply(e);
        Assert.False(Assert.Single(session.Agents).Finished);
    }

    [Theory]
    [InlineData("cli", "11111111-1111-1111-1111-111111111111")]
    [InlineData(null, "11111111-1111-1111-1111-111111111111")]
    [InlineData("subagent", null)]
    [InlineData("subagent", "not-an-id")]
    [InlineData("subagent", "22222222-2222-2222-2222-222222222222")]
    public void Ordinary_forks_and_invalid_parent_links_remain_separate(string? sourceKind, string? parent)
    {
        using var tree = new LogTree();
        var path = tree.CodexFile(Child);
        object? source = sourceKind == "subagent" ? new { subagent = "review" } : sourceKind;
        LogTree.Write(path, Line("session_meta", new { source, parent_thread_id = parent }));
        var file = new SessionLogFile(path, Child, SessionLogKind.CodexRollout);
        Assert.Equal(file, CodexLogIdentity.Identify(file));
    }

    [Fact]
    public void Partial_metadata_waits_until_its_newline_and_then_routes_to_the_parent()
    {
        using var tree = new LogTree();
        var path = tree.CodexFile(Child);
        var line = Line("session_meta", new { source = new { subagent = "review" }, parent_thread_id = Parent });
        LogTree.Write(path, line.TrimEnd());
        var file = new SessionLogFile(path, Child, SessionLogKind.CodexRollout);
        Assert.Null(CodexLogIdentity.Identify(file));
        LogTree.Append(path, "\n");
        var identified = Assert.IsType<SessionLogFile>(CodexLogIdentity.Identify(file));
        Assert.Equal(Parent, identified.SessionId);
        Assert.Equal(Child, identified.SubAgent?.AgentId);
    }

    [Fact]
    public void Invalid_unicode_in_metadata_is_contained()
    {
        using var tree = new LogTree();
        var path = tree.CodexFile(Child);
        LogTree.Write(path, "{\"type\":\"\\ud800\",\"payload\":{}}\n");
        var file = new SessionLogFile(path, Child, SessionLogKind.CodexRollout);
        Assert.Equal(file, CodexLogIdentity.Identify(file));
    }

    [Fact]
    public async Task Nested_children_belong_to_the_root_even_when_listed_before_their_parent()
    {
        using var tree = new LogTree();
        const string grandchild = "33333333-3333-3333-3333-333333333333";
        LogTree.Write(tree.CodexFile(grandchild), Line("session_meta", new { cwd = "/example", source = new { subagent = "review" }, parent_thread_id = Child }));
        LogTree.Write(tree.CodexFile(Child), Line("session_meta", new { cwd = "/example", source = new { subagent = "review" }, parent_thread_id = Parent }));
        LogTree.Write(tree.CodexFile(Parent), Line("session_meta", new { cwd = "/example", source = "cli" }));
        var catalog = new SessionCatalog();
        await using var follower = new SessionLogFollower(new SessionLogFollowerOptions
        { ClaudeProjectsRoot = tree.ClaudeRoot, CodexSessionsRoot = tree.CodexRoot }, catalog);
        await follower.StartAsync();
        var root = Assert.Single(catalog.Snapshot());
        Assert.Equal(2, root.Agents.Count);
        Assert.Equal(Child, root.Agents.Single(a => a.Id == grandchild).ParentAgentId);
    }

    [Fact]
    public void Missing_ancestors_and_cycles_do_not_create_false_root_sessions()
    {
        var child = new SessionLogFile("child", Parent, SessionLogKind.CodexSubAgent,
            new Switchboard.Infrastructure.Claude.SubAgentLog(Child, null, null));
        Assert.Null(CodexLogIdentity.Resolve(child, new Dictionary<string, SessionLogFile>()));
        var parent = new SessionLogFile("parent", Child, SessionLogKind.CodexSubAgent,
            new Switchboard.Infrastructure.Claude.SubAgentLog(Parent, null, null));
        Assert.Null(CodexLogIdentity.Resolve(child, new Dictionary<string, SessionLogFile> { [Parent] = parent, [Child] = child }));
        var root = new SessionLogFile("root", Parent, SessionLogKind.CodexRollout);
        Assert.Equal(Parent, CodexLogIdentity.Resolve(child, new Dictionary<string, SessionLogFile> { [Parent] = root })?.SessionId);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Reading_either_recent_member_loads_the_root_and_child_together(bool oldRoot, bool oldChild)
    {
        using var tree = new LogTree();
        var rootPath = tree.CodexFile(Parent);
        var childPath = tree.CodexFile(Child);
        LogTree.Write(rootPath, Line("session_meta", new { cwd = "/example", source = "cli" }));
        LogTree.Write(childPath, Line("session_meta", new { cwd = "/example", source = new { subagent = "review" }, parent_thread_id = Parent }));
        if (oldRoot) LogTree.MakeOld(rootPath);
        if (oldChild) LogTree.MakeOld(childPath);
        var catalog = new SessionCatalog();
        await using var follower = new SessionLogFollower(new SessionLogFollowerOptions
        { ClaudeProjectsRoot = tree.ClaudeRoot, CodexSessionsRoot = tree.CodexRoot }, catalog);
        await follower.StartAsync();
        var root = Assert.Single(catalog.Snapshot());
        Assert.Equal(AgentKind.Codex, root.Kind);
        Assert.NotNull(catalog.LaunchOf(Parent));
        Assert.Single(root.Agents);
        Assert.Equal(0, follower.Remaining);
    }

    [Fact]
    public async Task A_child_keeps_reporting_after_its_root_log_disappears()
    {
        using var tree = new LogTree();
        LogTree.Write(tree.CodexFile(Parent), Line("session_meta", new { cwd = "/example", source = "cli" }));
        LogTree.Write(tree.CodexFile(Child), Line("session_meta", new { cwd = "/example", source = new { subagent = "review" }, parent_thread_id = Parent }));
        var catalog = new SessionCatalog();
        await using var follower = new SessionLogFollower(new SessionLogFollowerOptions
        { ClaudeProjectsRoot = tree.ClaudeRoot, CodexSessionsRoot = tree.CodexRoot }, catalog);
        await follower.StartAsync();
        File.Delete(tree.CodexFile(Parent));
        LogTree.Append(tree.CodexFile(Child), Line("event_msg", new { type = "task_complete" }, 4));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (!catalog.Snapshot().Single().Agents.Single().Finished)
        {
            var version = catalog.Version;
            if (catalog.Snapshot().Single().Agents.Single().Finished) break;
            await catalog.WaitForChangeAsync(version, timeout.Token);
        }
    }

    [Fact]
    public async Task History_counts_root_sessions_and_loads_their_children()
    {
        using var tree = new LogTree();
        tree.WriteOld(tree.CodexFile(Parent), Line("session_meta", new { cwd = "/example", source = "cli" }));
        tree.WriteOld(tree.CodexFile(Child), Line("session_meta", new { cwd = "/example", source = new { subagent = "review" }, parent_thread_id = Parent }));
        var catalog = new SessionCatalog();
        await using var follower = new SessionLogFollower(new SessionLogFollowerOptions
        { ClaudeProjectsRoot = tree.ClaudeRoot, CodexSessionsRoot = tree.CodexRoot }, catalog);
        await follower.StartAsync();
        Assert.Equal(1, follower.Remaining);
        await follower.LoadAsync(1, CancellationToken.None);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (catalog.Snapshot().Single().Agents.Count == 0)
        {
            var version = catalog.Version;
            if (catalog.Snapshot().Single().Agents.Count > 0) break;
            await catalog.WaitForChangeAsync(version, timeout.Token);
        }
        Assert.Equal(AgentKind.Codex, catalog.Snapshot().Single().Kind);
        Assert.Equal(0, follower.Remaining);
    }

    [Fact]
    public async Task New_descendants_resolve_through_previously_loaded_ancestors()
    {
        using var tree = new LogTree();
        LogTree.Write(tree.CodexFile(Parent), Line("session_meta", new { cwd = "/example", source = "cli" }));
        LogTree.Write(tree.CodexFile(Child), Line("session_meta", new { cwd = "/example", source = new { subagent = "review" }, parent_thread_id = Parent }));
        var catalog = new SessionCatalog();
        await using var follower = new SessionLogFollower(new SessionLogFollowerOptions
        { ClaudeProjectsRoot = tree.ClaudeRoot, CodexSessionsRoot = tree.CodexRoot }, catalog);
        await follower.StartAsync();
        File.Delete(tree.CodexFile(Parent));
        const string grandchild = "33333333-3333-3333-3333-333333333333";
        LogTree.Write(tree.CodexFile(grandchild), Line("session_meta", new { cwd = "/example", source = new { subagent = "review" }, parent_thread_id = Child }));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (catalog.Snapshot().Single().Agents.Count < 2)
        {
            var version = catalog.Version;
            if (catalog.Snapshot().Single().Agents.Count >= 2) break;
            await catalog.WaitForChangeAsync(version, timeout.Token);
        }
        Assert.Equal(Child, catalog.Snapshot().Single().Agents.Single(a => a.Id == grandchild).ParentAgentId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Recreated_child_paths_use_the_new_header_instead_of_the_deleted_identity(bool emptyFirst)
    {
        using var tree = new LogTree();
        var childPath = tree.CodexFile(Child);
        LogTree.Write(tree.CodexFile(Parent), Line("session_meta", new { cwd = "/example", source = "cli" }));
        LogTree.Write(childPath, Line("session_meta", new { cwd = "/example", source = new { subagent = "review" }, parent_thread_id = Parent }));
        var catalog = new SessionCatalog();
        await using var follower = new SessionLogFollower(new SessionLogFollowerOptions
        { ClaudeProjectsRoot = tree.ClaudeRoot, CodexSessionsRoot = tree.CodexRoot }, catalog);
        await follower.StartAsync();
        File.Delete(childPath);
        await Task.Delay(TimeSpan.FromSeconds(1.5)); // Existing follower integration convention: three polls see deletion.
        if (emptyFirst)
        {
            LogTree.Write(childPath, "");
            await Until(() => catalog.Snapshot().Single(s => s.Id == Parent).Agents.Count == 0, catalog);
            LogTree.Append(childPath, Line("session_meta", new { cwd = "/replacement", source = "cli" }).TrimEnd());
            Assert.Null(catalog.LaunchOf(Child));
            LogTree.Append(childPath, "\n");
        }
        else LogTree.Write(childPath, Line("session_meta", new { cwd = "/replacement", source = "cli" }));
        await Until(() => catalog.LaunchOf(Child) is not null, catalog);
        Assert.Empty(catalog.Snapshot().Single(s => s.Id == Parent).Agents);
        Assert.Equal(AgentKind.Codex, catalog.Snapshot().Single(s => s.Id == Child).Kind);
    }

    private static async Task Until(Func<bool> condition, SessionCatalog catalog)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (!condition())
        {
            var version = catalog.Version;
            if (condition()) break;
            await catalog.WaitForChangeAsync(version, timeout.Token);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Replaced_headers_refresh_identity_without_an_observed_deletion(bool atomic)
    {
        using var tree = new LogTree();
        var childPath = tree.CodexFile(Child);
        LogTree.Write(tree.CodexFile(Parent), Line("session_meta", new { cwd = "/example", source = "cli" }));
        LogTree.Write(childPath, Line("session_meta", new { cwd = "/example", source = new { subagent = "review" }, parent_thread_id = Parent }));
        var catalog = new SessionCatalog();
        await using var follower = new SessionLogFollower(new SessionLogFollowerOptions
        { ClaudeProjectsRoot = tree.ClaudeRoot, CodexSessionsRoot = tree.CodexRoot }, catalog);
        await follower.StartAsync();
        var replacement = Line("session_meta", new { cwd = "/replacement", source = "cli" });
        if (atomic)
        {
            var temp = childPath + ".replacement";
            LogTree.Write(temp, replacement);
            File.Move(temp, childPath, overwrite: true);
        }
        else LogTree.Write(childPath, replacement);
        await Until(() => catalog.LaunchOf(Child) is not null, catalog);
        Assert.Empty(catalog.Snapshot().Single(s => s.Id == Parent).Agents);
    }
}
