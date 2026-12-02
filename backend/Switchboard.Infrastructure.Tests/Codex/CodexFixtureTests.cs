using System.Text.Json;
using Switchboard.Domain.Sessions;
using Switchboard.Infrastructure.Codex;

namespace Switchboard.Infrastructure.Tests.Codex;

/// <summary>Every captured Codex rollout is read end to end into a session.</summary>
public sealed class CodexFixtureTests
{
    public static TheoryData<string> Rollouts()
    {
        var data = new TheoryData<string>();
        foreach (var path in Fixtures.CodexRollouts())
        {
            data.Add(Path.GetRelativePath(Fixtures.CodexSessionsRoot, path));
        }

        return data;
    }

    [Fact]
    public void There_is_at_least_one_codex_fixture()
    {
        Assert.NotEmpty(Fixtures.CodexRollouts());
    }

    [Theory]
    [MemberData(nameof(Rollouts))]
    public void Every_line_of_the_fixture_is_recognised_and_its_raw_line_kept(string rollout)
    {
        var (session, events, lines) = ReadAll(rollout);

        Assert.Equal(0, session.Diagnostics.Unrecognised);
        Assert.All(events, e => Assert.Contains(e.Raw, lines));
        Assert.Equal(lines.Length, events.Select(e => e.Raw).Distinct().Count());
    }

    [Theory]
    [MemberData(nameof(Rollouts))]
    public void Token_increments_add_up_to_the_last_total_codex_reported(string rollout)
    {
        var (session, _, lines) = ReadAll(rollout);
        var total = LastTotalTokenUsage(lines);

        Assert.Equal(total.GetProperty("input_tokens").GetInt64(), session.Tokens.Input + session.Tokens.CacheRead + session.Tokens.CacheCreation);
        Assert.Equal(total.GetProperty("cached_input_tokens").GetInt64(), session.Tokens.CacheRead);
        Assert.Equal(total.GetProperty("output_tokens").GetInt64(), session.Tokens.Output);
        Assert.Equal(total.GetProperty("reasoning_output_tokens").GetInt64(), session.Tokens.Reasoning);
        Assert.Equal(total.GetProperty("total_tokens").GetInt64(), session.Tokens.Total);
    }

    [Fact]
    public void The_ls_fixture_gives_the_expected_session()
    {
        var (session, events, _) = ReadAll(Path.GetRelativePath(Fixtures.CodexSessionsRoot, Fixtures.CodexRollouts().Single()));

        Assert.Equal(AgentKind.Codex, session.Kind);
        Assert.Equal("/Users/example/demo-project", session.ProjectDirectory);
        Assert.Null(session.WorktreePath);
        Assert.Equal("feature/demo-branch", session.GitBranch);
        Assert.Equal("gpt-6-astra", session.Model);
        Assert.Equal(DateTimeOffset.Parse("2026-12-01T18:47:53.359Z"), session.StartedAt);
        Assert.Equal(DateTimeOffset.Parse("2026-12-01T18:47:59.177Z"), session.LastActivityAt);
        Assert.Equal(new TokenUsage(27623 + 205, 50, 27520, 0, 0), session.Tokens);
        Assert.Equal(new LastMessage(MessageRole.Assistant, "alpha.txt, beta.txt"), session.LastMessage);
        Assert.Null(session.CurrentTool);
        Assert.Equal(new Attention(AttentionKind.Finished, null), session.Attention);

        var started = Assert.Single(events, e => e.Payload is ToolCallStarted).Payload;
        Assert.Equal(new ToolCallStarted("call_4aacc35dec4342a7a8fe35f84e10c4cb", "exec", "ls"), started);
        var finished = Assert.Single(events, e => e.Payload is ToolCallFinished).Payload;
        Assert.Equal(new ToolCallFinished("call_4aacc35dec4342a7a8fe35f84e10c4cb", false), finished);

        var messages = events.Select(e => e.Payload).OfType<MessageAdded>().ToList();
        Assert.Equal(
            [
                new MessageAdded(MessageRole.User, "Fixture run for a test suite. Run ls in the current directory, then reply with one line listing the file names."),
                new MessageAdded(MessageRole.Assistant, "I’ll list the current directory.\n"),
                new MessageAdded(MessageRole.Assistant, "alpha.txt, beta.txt"),
            ],
            messages);
        Assert.Equal(2, events.Count(e => e.Payload is TokensUsed));
        Assert.Equal(15, session.Diagnostics.Ignored);
    }

    private static (Session Session, List<SessionEvent> Events, string[] Lines) ReadAll(string rollout)
    {
        var lines = File.ReadAllLines(Path.Combine(Fixtures.CodexSessionsRoot, rollout));
        var sessionId = Path.GetFileNameWithoutExtension(rollout);
        var reader = new CodexRolloutReader(sessionId);
        var session = new Session(sessionId);
        var events = lines.SelectMany(reader.Read).ToList();
        foreach (var e in events)
        {
            session.Apply(e);
        }

        return (session, events, lines);
    }

    private static JsonElement LastTotalTokenUsage(string[] lines)
    {
        JsonElement? total = null;
        foreach (var line in lines)
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            if (root.GetProperty("type").GetString() == "event_msg"
                && root.GetProperty("payload").GetProperty("type").GetString() == "token_count"
                && root.GetProperty("payload").GetProperty("info").ValueKind == JsonValueKind.Object)
            {
                total = root.GetProperty("payload").GetProperty("info").GetProperty("total_token_usage").Clone();
            }
        }

        return total ?? throw new InvalidOperationException("The fixture records no token total.");
    }
}
