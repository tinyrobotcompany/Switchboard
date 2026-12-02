using System.Text.Json;
using Switchboard.Domain.Sessions;
using Switchboard.Infrastructure.Claude;

namespace Switchboard.Infrastructure.Tests.Claude;

/// <summary>Reads the sanitised Claude Code fixture (test/fixtures/README.md) line by line into a session.</summary>
public sealed class ClaudeTranscriptFixtureTests
{
    private const string SessionId = "69041085-fbe6-4588-a58e-b6b93c29f697";
    private const string ProjectFolder = "claude/projects/-Users-example-demo-project/";
    private const string MainTranscript = ProjectFolder + SessionId + ".jsonl";
    private const string SubAgentTranscript = ProjectFolder + SessionId + "/subagents/agent-aa7b757e53da1fa89.jsonl";

    [Fact]
    public void The_main_transcript_builds_the_session_with_no_unrecognised_lines()
    {
        var session = Replay(MainTranscript);

        Assert.Equal(0, session.Diagnostics.Unrecognised);
        Assert.True(session.Diagnostics.Ignored > 0);
        Assert.Equal(AgentKind.ClaudeCode, session.Kind);
        Assert.Equal("/Users/example/demo-project", session.ProjectDirectory);
        Assert.Null(session.WorktreePath);
        Assert.Equal("feature/demo-branch", session.GitBranch);
        Assert.Equal("claude-haiku-5-5", session.Model);
        Assert.Equal(DateTimeOffset.Parse("2026-12-01T18:47:28.065Z"), session.StartedAt);
        Assert.Equal(DateTimeOffset.Parse("2026-12-01T18:47:37.231Z"), session.LastActivityAt);
        Assert.Null(session.CurrentTool);
        Assert.Equal(MessageRole.Assistant, session.LastMessage?.Role);
        Assert.StartsWith("Step 1: the subagent reported two files", session.LastMessage?.Text);
        Assert.Empty(session.Agents);
    }

    [Fact]
    public void The_main_transcript_counts_each_message_usage_once()
    {
        var session = Replay(MainTranscript);

        Assert.Equal(new TokenUsage(Input: 10, Output: 867, CacheRead: 89890, CacheCreation: 20296, Reasoning: 435), session.Tokens);
    }

    [Fact]
    public void The_main_and_sub_agent_usage_add_up_to_the_logged_cost_state()
    {
        // cost-state covers the whole run, sub-agent included. The sub-agent's share is summed here
        // independently, because its lines are read by the sub-agent work (#30), not by this reader.
        var logged = CostStateTotal(MainTranscript);
        var mainSession = Replay(MainTranscript).Tokens;

        Assert.Equal(logged, mainSession.Add(UsageSummedPerMessage(SubAgentTranscript)));
    }

    [Fact]
    public void The_sub_agent_transcript_is_ignored_for_now_and_recognised()
    {
        var session = Replay(SubAgentTranscript);

        Assert.Equal(0, session.Diagnostics.Unrecognised);
        Assert.Equal(FixtureFiles.LinesOf(SubAgentTranscript).Count(), session.Diagnostics.Ignored);
        Assert.Equal(TokenUsage.Zero, session.Tokens);
    }

    [Fact]
    public void Every_event_keeps_its_source_line()
    {
        var reader = new ClaudeTranscriptReader(SessionId);
        foreach (var line in FixtureFiles.LinesOf(MainTranscript))
        {
            Assert.All(reader.Read(line), e => Assert.Same(line, e.Raw));
        }
    }

    private static Session Replay(string transcript)
    {
        var reader = new ClaudeTranscriptReader(SessionId);
        var session = new Session(SessionId);
        foreach (var line in FixtureFiles.LinesOf(transcript))
        {
            foreach (var e in reader.Read(line))
            {
                session.Apply(e);
            }
        }

        return session;
    }

    private static TokenUsage CostStateTotal(string transcript)
    {
        var line = FixtureFiles.LinesOf(transcript).Single(l => l.Contains("\"type\":\"cost-state\"", StringComparison.Ordinal));
        using var json = JsonDocument.Parse(line);
        var total = TokenUsage.Zero;
        foreach (var model in json.RootElement.GetProperty("modelUsage").EnumerateObject())
        {
            var usage = model.Value;
            total = total.Add(new TokenUsage(
                usage.GetProperty("inputTokens").GetInt64(),
                usage.GetProperty("outputTokens").GetInt64(),
                usage.GetProperty("cacheReadInputTokens").GetInt64(),
                usage.GetProperty("cacheCreationInputTokens").GetInt64(),
                usage.GetProperty("thinkingTokens").GetInt64()));
        }

        return total;
    }

    private static TokenUsage UsageSummedPerMessage(string transcript)
    {
        var seen = new HashSet<string>();
        var total = TokenUsage.Zero;
        foreach (var line in FixtureFiles.LinesOf(transcript))
        {
            using var json = JsonDocument.Parse(line);
            if (!json.RootElement.TryGetProperty("message", out var message)
                || message.ValueKind != JsonValueKind.Object
                || !message.TryGetProperty("usage", out var usage)
                || !seen.Add(message.GetProperty("id").GetString()!))
            {
                continue;
            }

            var thinking = usage.TryGetProperty("output_tokens_details", out var details)
                && details.TryGetProperty("thinking_tokens", out var t) ? t.GetInt64() : 0;
            total = total.Add(new TokenUsage(
                usage.GetProperty("input_tokens").GetInt64(),
                usage.GetProperty("output_tokens").GetInt64(),
                usage.GetProperty("cache_read_input_tokens").GetInt64(),
                usage.GetProperty("cache_creation_input_tokens").GetInt64(),
                thinking));
        }

        return total;
    }
}
