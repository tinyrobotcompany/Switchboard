using System.Text.Json;
using Switchboard.Domain.Sessions;
using Switchboard.Infrastructure.Git;

namespace Switchboard.Infrastructure.Claude;

/// <summary>
/// Interprets one parsed transcript line. It works on a copy of the reader's state, which the reader keeps
/// only when the whole line was read, so a bad line changes nothing.
/// </summary>
internal sealed partial class ClaudeLineInterpreter(
    ReaderState state, IReadOnlySet<string> countedMessages, GitLocator git, bool readSidechain = false)
{
    // Claude Code writes this model name on lines it makes up itself, such as API error messages.
    private const string SyntheticModel = "<synthetic>";

    // Assistant content blocks that carry nothing the session model shows.
    private static readonly HashSet<string> KnownSilentBlocks = new(StringComparer.Ordinal) { "thinking", "redacted_thinking" };

    private readonly List<EventPayload> payloads = [];

    public ReaderState State { get; private set; } = state;

    /// <summary>The message id whose usage this line reported, if any.</summary>
    public string? CountedMessage { get; private set; }

    public IReadOnlyList<EventPayload> Interpret(JsonElement root)
    {
        if (!readSidechain && IsTrue(root, "isSidechain"))
        {
            return [new IgnoredLine("sidechain")];
        }

        var type = OptionalString(root, "type") ?? throw new UnreadableLineException("no line type");
        AddLocation(root);
        var lineType = type switch
        {
            "user" => ReadUser(root),
            "assistant" => ReadAssistant(root),
            "ai-title" => Add(new TitleChanged(root.GetProperty("aiTitle").GetString()!), type),
            "pr-link" => Add(new PullRequestOpened(root.GetProperty("prNumber").GetInt32(), root.GetProperty("prUrl").GetString()!), type),
            "system" => ReadSystem(root),
            "queue-operation" => ReadQueue(root),
            _ when ClaudeLineTypes.IsIgnored(type) => type,
            _ => throw new UnreadableLineException($"unknown line type '{type}'"),
        };

        if (payloads.Count == 0 || payloads.All(p => p is SessionStarted or LocationChanged))
        {
            payloads.Add(new IgnoredLine(lineType));
        }

        return payloads;
    }

    private void AddLocation(JsonElement root)
    {
        if (!root.TryGetProperty("cwd", out var cwd))
        {
            return;
        }

        var directory = cwd.GetString()!;
        // A line without the gitBranch key keeps the branch; an empty value clears it.
        var recorded = root.TryGetProperty("gitBranch", out _)
            ? OptionalString(root, "gitBranch") is { Length: > 0 } name ? name : null
            : State.GitBranch;
        // The session belongs to the Git repository of its folder (a worktree to its main repository), on the branch Git
        // has checked out now (none for a detached HEAD); a folder outside any repository keeps what the line records.
        var repository = git.Locate(directory);
        if (State.Repository is { } own && repository?.Repository != own)
        {
            return; // Work in another repository, or outside any, keeps the session's own (Simon, 2026-12-09).
        }

        var branch = repository is null ? recorded : repository.Branch;
        var workingTree = repository?.WorkingTree ?? directory; // Another folder of the same repository is no move.
        if (!State.Started)
        {
            payloads.Add(new SessionStarted(AgentKind.ClaudeCode, workingTree, branch, repository?.Repository, directory));
        }
        else if (workingTree != State.WorkingDirectory || branch != State.GitBranch)
        {
            payloads.Add(new LocationChanged(workingTree, branch, repository?.Repository));
        }

        State = State with { Started = true, WorkingDirectory = workingTree, GitBranch = branch, Repository = repository?.Repository };
    }

    private string ReadUser(JsonElement root)
    {
        // Meta or system-made lines carry no message from Simon, but their tool results still count.
        var injected = IsTrue(root, "isMeta") || root.TryGetProperty("origin", out _);
        if (!root.TryGetProperty("message", out var message)
            || message.ValueKind != JsonValueKind.Object
            || !message.TryGetProperty("content", out var content))
        {
            return injected ? "user/meta" : throw new UnreadableLineException("user line without message content");
        }

        var texts = new List<string>();
        foreach (var block in SplitContent(content, texts).Where(b => OptionalString(b, "type") == "tool_result"))
        {
            var call = block.GetProperty("tool_use_id").GetString()!;
            payloads.Add(new ToolCallFinished(call, IsTrue(block, "is_error")));
            if (State.Stopping?.TryGetValue(call, out var stopped) == true)
            {
                State = State with { Stopping = State.Stopping.Remove(call) };
                if (!IsTrue(block, "is_error"))
                {
                    Forget(stopped);
                }
            }
        }

        NoteBackgroundStart(root);
        // Finished foreground calls no longer need their command retained for a future background result.
        foreach (var call in payloads.OfType<ToolCallFinished>())
        {
            State = State with { ShellCommands = State.ShellCommands?.Remove(call.ToolCallId) };
        }
        NoteBackgroundEnd(texts);

        if (injected)
        {
            return "user/meta";
        }

        if (texts.Count == 0)
        {
            return "user";
        }

        var text = string.Join('\n', texts);
        if (UserText.IsInjected(text))
        {
            return "user/meta";
        }

        // Simon stopped the turn himself: it waits for his next message, not an error (Simon, 2026-12-10).
        payloads.Add(UserText.IsInterruption(text)
            ? new AttentionRaised(AttentionKind.Finished, text.Trim().Trim('[', ']'))
            : new MessageAdded(MessageRole.User, text));
        return "user";
    }

    private string ReadAssistant(JsonElement root)
    {
        var message = root.GetProperty("message");
        AddModel(message);
        AddUsage(message);

        var texts = new List<string>();
        AttentionRaised? question = null;
        foreach (var block in SplitContent(message.GetProperty("content"), texts))
        {
            var blockType = OptionalString(block, "type");
            if (blockType == "tool_use")
            {
                var name = block.GetProperty("name").GetString()!;
                var input = block.TryGetProperty("input", out var value) ? value : default;
                payloads.Add(new ToolCallStarted(block.GetProperty("id").GetString()!, name, ToolSummary.For(name, input)));
                if (name is "Bash" or "PowerShell")
                {
                    var call = block.GetProperty("id").GetString()!;
                    State = State with { ShellCommands = (State.ShellCommands ?? System.Collections.Immutable.ImmutableDictionary<string, string>.Empty)
                        .SetItem(call, OptionalString(input, "command") ?? "Background shell") };
                }
                if (StopsTask(name, input) is { } stopped)
                {
                    // Stopped by the agent, no notice will come: it ends once the stop succeeds (Codex review of #152).
                    var call = block.GetProperty("id").GetString()!;
                    State = State with { Stopping = (State.Stopping ?? System.Collections.Immutable.ImmutableDictionary<string, string>.Empty).SetItem(call, stopped) };
                }

                if (name == AskUserQuestion)
                {
                    question = new AttentionRaised(AttentionKind.QuestionToSimon, QuestionText(input));
                }
            }
            else if (!KnownSilentBlocks.Contains(blockType ?? ""))
            {
                // Counted so a new block type shows up in diagnostics; the rest of the line is still read.
                payloads.Add(new UnrecognisedLine($"unknown assistant content block '{blockType}'"));
            }
        }

        var text = texts.Count == 0 ? null : string.Join('\n', texts);
        if (IsTrue(root, "isApiErrorMessage") || HasValue(root, "error"))
        {
            payloads.Add(new AttentionRaised(AttentionKind.Error, text ?? ErrorCode(root)));
        }
        else if (text is not null)
        {
            payloads.Add(new MessageAdded(MessageRole.Assistant, text));
        }

        if (question is not null)
        {
            // Last: a message in the same line would otherwise clear it. The answer (its tool result) clears it.
            payloads.Add(question);
        }

        return "assistant";
    }

    /// <summary>
    /// Claude Code's question to Simon: it waits for his answer, it does not work (Simon, 2026-12-11: listed as Working
    /// while it waited for him).
    /// </summary>
    private const string AskUserQuestion = "AskUserQuestion";

    /// <summary>The first question asked, saying how many more there are, or null when none can be read.</summary>
    private static string? QuestionText(JsonElement input)
    {
        if (input.ValueKind != JsonValueKind.Object || !input.TryGetProperty("questions", out var questions)
            || questions.ValueKind != JsonValueKind.Array || questions.GetArrayLength() == 0
            || questions[0].ValueKind != JsonValueKind.Object || !questions[0].TryGetProperty("question", out var first)
            || first.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var more = questions.GetArrayLength() - 1;
        return more switch
        {
            0 => first.GetString(),
            1 => $"{first.GetString()} (and 1 more question)",
            _ => $"{first.GetString()} (and {more} more questions)",
        };
    }

    private void AddModel(JsonElement message)
    {
        var model = OptionalString(message, "model");
        if (model is null || model == SyntheticModel || model == State.Model)
        {
            return;
        }

        payloads.Add(new ModelChanged(model));
        State = State with { Model = model };
    }

    /// <summary>Claude repeats a message's usage on every content-block line, so it counts once per message id.</summary>
    private void AddUsage(JsonElement message)
    {
        if (!message.TryGetProperty("usage", out var usage))
        {
            return;
        }

        // Without a message id the usage cannot be counted exactly once, so it is skipped.
        if (OptionalString(message, "id") is not { Length: > 0 } messageId || countedMessages.Contains(messageId))
        {
            return;
        }

        var thinking = usage.TryGetProperty("output_tokens_details", out var details) ? Count(details, "thinking_tokens") : 0;
        payloads.Add(new TokensUsed(new TokenUsage(
            Count(usage, "input_tokens"),
            Count(usage, "output_tokens"),
            Count(usage, "cache_read_input_tokens"),
            Count(usage, "cache_creation_input_tokens"),
            thinking)));
        CountedMessage = messageId;
    }

    private string ReadSystem(JsonElement root)
    {
        var lineType = $"system/{OptionalString(root, "subtype")}";
        if (lineType == "system/turn_duration")
        {
            payloads.Add(new AttentionRaised(AttentionKind.Finished, null));
            // A sub-agent wait goes on after the turn. Shells have their own lifecycle and never restart a turn.
            // Finished clears the running tools, so each is reported again, once per turn end.
            foreach (var (id, what) in State.Background ?? [])
            {
                payloads.Add(new ToolCallStarted(BackgroundCall(id), BackgroundTool, what));
            }

            State = State with { Announced = [.. (State.Background ?? []).Keys] };
        }
        else if (!ClaudeLineTypes.IsIgnored(lineType))
        {
            throw new UnreadableLineException($"unknown line type '{lineType}'");
        }

        return lineType;
    }

    /// <summary>
    /// A notice queued for the agent: a background task's notice is queued the moment it ends, also while the agent
    /// works, when no user line ever carries it.
    /// </summary>
    private string ReadQueue(JsonElement root)
    {
        if (OptionalString(root, "operation") == "enqueue" && OptionalString(root, "content") is { } content)
        {
            NoteBackgroundEnd([content]);
        }

        return "queue-operation";
    }

    private const string BackgroundTool = "Background";

    private static string BackgroundCall(string taskId) => $"background:{taskId}";

    /// <summary>A tool result that says its command or sub-agent goes on in the background.</summary>
    private void NoteBackgroundStart(JsonElement root)
    {
        if (!root.TryGetProperty("toolUseResult", out var result) || result.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        if (OptionalString(result, "backgroundTaskId") is { } shell)
        {
            var command = "Background shell";
            if (root.TryGetProperty("message", out var message) && message.TryGetProperty("content", out var content)
                && content.ValueKind == JsonValueKind.Array)
            {
                foreach (var block in content.EnumerateArray())
                {
                    if (OptionalString(block, "tool_use_id") is { } call && State.ShellCommands?.GetValueOrDefault(call) is { } original)
                    {
                        command = original;
                    }
                }
            }
            State = State with { Shells = (State.Shells ?? []).Add(shell) };
            payloads.Add(new BackgroundShellStarted(shell, command));
        }
        else if (IsTrue(result, "isAsync") && OptionalString(result, "agentId") is { } agent)
        {
            Remember(agent, BackgroundAgent);
        }
        else if (OptionalString(result, "agentId") is { } answered)
        {
            payloads.Add(new AgentPayload(answered, new SubAgentFinished())); // Its answer: it has ended (issue #30).
        }
    }

    /// <summary>Claude Code's notice that a background task finished, failed or was stopped.</summary>
    private void NoteBackgroundEnd(List<string> texts)
    {
        foreach (var text in texts)
        {
            foreach (System.Text.RegularExpressions.Match notice in TaskNotification().Matches(text))
            {
                var id = notice.Groups[1].Value;
                Forget(id);
            }
        }
    }

    private static string? StopsTask(string name, JsonElement input) =>
        input.ValueKind != JsonValueKind.Object ? null
        : name == "TaskStop" ? OptionalString(input, "task_id") ?? OptionalString(input, "shell_id")
        : name is "KillShell" or "KillBash" ? OptionalString(input, "shell_id")
        : null;

    private const string BackgroundAgent = "waiting for a sub-agent it runs in the background";

    private void Remember(string id, string what) =>
        State = State with { Background = (State.Background ?? System.Collections.Immutable.ImmutableDictionary<string, string>.Empty).SetItem(id, what) };

    /// <summary>Its wait ends; only a wait reported at a turn's end is reported as ended (Codex review of #152).</summary>
    private void Forget(string id)
    {
        if (State.Shells?.Contains(id) == true)
        {
            payloads.Add(new BackgroundShellFinished(id));
            State = State with { Shells = State.Shells.Remove(id) };
        }
        if (State.Announced?.Contains(id) == true)
        {
            payloads.Add(new ToolCallFinished(BackgroundCall(id), false));
        }

        if (State.Background?.GetValueOrDefault(id) == BackgroundAgent)
        {
            payloads.Add(new AgentPayload(id, new SubAgentFinished())); // Finished, failed or stopped (issue #30).
        }

        State = State with { Background = State.Background?.Remove(id), Announced = State.Announced?.Remove(id) };
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"<task-notification>\s*<task-id>([^<\s]+)</task-id>")]
    private static partial System.Text.RegularExpressions.Regex TaskNotification();

    private string Add(EventPayload payload, string lineType)
    {
        payloads.Add(payload);
        return lineType;
    }

    /// <summary>Adds the message's text to <paramref name="texts"/> and returns its other content blocks.</summary>
    private static List<JsonElement> SplitContent(JsonElement content, List<string> texts)
    {
        if (content.ValueKind == JsonValueKind.String)
        {
            texts.Add(content.GetString()!);
            return [];
        }

        if (content.ValueKind != JsonValueKind.Array)
        {
            throw new UnreadableLineException("message content is neither text nor a list of blocks");
        }

        var others = new List<JsonElement>();
        foreach (var block in content.EnumerateArray())
        {
            if (OptionalString(block, "type") == "text")
            {
                texts.Add(block.GetProperty("text").GetString()!);
            }
            else
            {
                others.Add(block);
            }
        }

        return others;
    }

    private static string? ErrorCode(JsonElement root) =>
        root.TryGetProperty("error", out var error) && error.ValueKind != JsonValueKind.Null
            ? error.ValueKind == JsonValueKind.String ? error.GetString() : error.GetRawText()
            : null;

    private static long Count(JsonElement usage, string name) =>
        usage.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null ? value.GetInt64() : 0;

    private static bool IsTrue(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static bool HasValue(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null;

    private static string? OptionalString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
