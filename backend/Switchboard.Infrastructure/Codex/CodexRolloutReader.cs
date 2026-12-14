using System.Globalization;
using System.Text.Json;
using Switchboard.Domain.Sessions;
using Switchboard.Infrastructure.Git;

namespace Switchboard.Infrastructure.Codex;

/// <summary>
/// Turns the lines of one Codex rollout file (<c>~/.codex/sessions/…/rollout-*.jsonl</c>) into session events.
/// Each line is <c>{timestamp, type, payload}</c>. It never throws on a line: anything it cannot interpret becomes an
/// <see cref="UnrecognisedLine"/> that keeps the raw line (PRD OBS-07). Its only reads outside the log are the Git
/// files of the folders commands run in, so the session belongs to the repository of its latest command.
/// </summary>
public sealed partial class CodexRolloutReader
{
    // Line types Codex writes that the session model does not use.
    private static readonly HashSet<string> IgnoredTypes =
    [
        "world_state",
        "token_usage_record", // Repeats the usage of the event_msg/token_count that follows it.
        "inter_agent_communication_metadata",
        "event_msg/task_started",
        "event_msg/item_completed",
        "event_msg/thread_settings_applied",
        "response_item/reasoning",
        "response_item/additional_tools",
        "response_item/compaction",
        "response_item/agent_message",
    ];

    private readonly string sessionId;
    private string? model;
    private string? lastTotal;
    private readonly GitLocator git;
    private string? turnDirectory; // Where a command without a workdir runs.
    private GitLocation? location; // The repository the session is in.
    private LocationChanged? moved; // Set while a line is read, when its command moved the session.
    private readonly CodexApprovals approvals;
    private AttentionRaised? asks; // Set while a line is read, when its command waits for Simon's decision.
    private (string CallId, string Text)? question; // A question to Simon (request_user_input_async) not yet answered.

    public CodexRolloutReader(string sessionId, GitLocator? git = null)
        : this(sessionId, git, approvals: null)
    {
    }

    /// <summary>A reader that asks <paramref name="approvals"/> which commands wait for Simon (Simon's own rules when null).</summary>
    public CodexRolloutReader(string sessionId, GitLocator? git, CodexApprovals? approvals)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        this.sessionId = sessionId;
        this.git = git ?? new GitLocator();
        this.approvals = approvals ?? CodexApprovals.ForUser();
    }

    /// <summary>Reads one line of the rollout file.</summary>
    public IReadOnlyList<SessionEvent> Read(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(line);
        }
        catch (JsonException ex)
        {
            return [Event(line, null, new UnrecognisedLine($"Invalid JSON: {ex.Message}"))];
        }

        using (document)
        {
            var root = document.RootElement;
            var timestamp = TimestampOf(root);
            moved = null;
            asks = null;
            var payload = PayloadOrReason(root);
            var events = new List<SessionEvent> { Event(line, timestamp, payload) };
            if (moved is { } location) events.Add(Event(line, timestamp, location));
            if (asks is { } request) events.Add(Event(line, timestamp, request)); // After the call, which clears attention.
            return events;
        }
    }

    private SessionEvent Event(string line, DateTimeOffset? timestamp, EventPayload payload) =>
        new(sessionId, null, timestamp, line, payload);

    private static DateTimeOffset? TimestampOf(JsonElement root)
    {
        try
        {
            return LineFields.Find(root, "timestamp") is { ValueKind: JsonValueKind.String } value
                && DateTimeOffset.TryParse(value.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time)
                    ? time
                    : null;
        }
        catch (InvalidOperationException)
        {
            return null; // Valid JSON that is not valid text, such as a lone surrogate.
        }
    }

    private EventPayload PayloadOrReason(JsonElement root)
    {
        try
        {
            return Interpret(root);
        }
        // InvalidOperationException: valid JSON whose string is not valid text, such as a lone surrogate.
        catch (Exception ex) when (ex is UnreadableLineException or ArgumentException or InvalidOperationException)
        {
            return new UnrecognisedLine(ex.Message);
        }
    }

    private EventPayload Interpret(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new UnreadableLineException("The line is not a JSON object.");
        }

        var type = LineFields.RequiredText(root, "type", "The line");
        var payload = LineFields.Required(root, "payload", $"The {type} line");
        var lineType = type is "event_msg" or "response_item"
            ? $"{type}/{LineFields.RequiredText(payload, "type", $"The {type} payload")}"
            : type;

        if (IgnoredTypes.Contains(lineType))
        {
            return new IgnoredLine(lineType);
        }

        return lineType switch
        {
            "session_meta" => SessionStarted(payload),
            "turn_context" => TurnContext(payload),
            "response_item/message" => Answered(Message(payload)),
            "response_item/custom_tool_call" => Command(payload, ToolCalls.SummariseInput(
                LineFields.RequiredText(payload, "name", "The tool call"), LineFields.Text(payload, "input", "The tool call") ?? "")),
            "response_item/function_call" => Command(payload, ToolCalls.SummariseArguments(
                LineFields.Text(payload, "arguments", "The tool call"))),
            "response_item/custom_tool_call_output" or "response_item/function_call_output" => Accepted(payload, ToolCallFinished(payload)),
            "event_msg/token_count" => TokenCount(payload),
            // A turn that ends with Simon's question unanswered waits for him (issue #51).
            "event_msg/task_complete" => question is { } open
                ? new AttentionRaised(AttentionKind.QuestionToSimon, open.Text)
                : new AttentionRaised(AttentionKind.Finished, null),
            // Simon stopped the turn (interrupted, replaced): it waits for his next message, not an error (Simon, 2026-12-10).
            "event_msg/turn_aborted" => new AttentionRaised(AttentionKind.Finished, LineFields.Text(payload, "reason", "The aborted turn")),
            "event_msg/error" => new AttentionRaised(AttentionKind.Error, LineFields.Text(payload, "message", "The error")),
            _ => throw new UnreadableLineException($"Unknown line type {lineType}."),
        };
    }

    private SessionStarted SessionStarted(JsonElement payload)
    {
        var branch = LineFields.Find(payload, "git") is { } meta ? LineFields.Text(meta, "branch", "The session_meta git") : null;
        var directory = LineFields.RequiredText(payload, "cwd", "The session_meta payload");
        turnDirectory = directory;
        location = git.Locate(directory);
        return location is { } repository
            ? new SessionStarted(AgentKind.Codex, repository.WorkingTree, repository.Branch, repository.Repository, directory)
            : new SessionStarted(AgentKind.Codex, directory, branch);
    }

    /// <summary>
    /// A tool call. When it runs a command (<c>exec_command</c>), the session follows the command's folder (its
    /// <c>workdir</c>, or else the turn's <c>cwd</c>) within its own repository, or into the first repository it works
    /// in when it started outside one. Another repository, or a folder outside any, moves nothing: the session keeps
    /// its repository's name (Simon, 2026-12-09).
    /// </summary>
    private ToolCallStarted Command(JsonElement payload, string summary)
    {
        var started = ToolCallStarted(payload, summary);
        if (LineFields.Text(payload, "name", "The tool call") == AskSimon)
        {
            question = (started.ToolCallId, QuestionText(LineFields.Text(payload, "arguments", "The tool call")));
        }

        if (approvals.Request(LineFields.Text(payload, "input", "The tool call") ?? LineFields.Text(payload, "arguments", "The tool call")) is { } request)
        {
            asks = new AttentionRaised(AttentionKind.PermissionPrompt, request);
        }

        if (SafeCommandFolder(payload) is { } folder && git.Locate(folder) is { } repository
            && (location is null || repository.Repository == location.Repository)
            && (repository.WorkingTree != location?.WorkingTree || repository.Branch != location?.Branch))
        {
            location = repository;
            moved = new LocationChanged(repository.WorkingTree, repository.Branch, repository.Repository);
        }

        return started;
    }

    /// <summary>Codex's tool for asking Simon questions; accepted at once, answered in his next message (issue #51).</summary>
    private const string AskSimon = "request_user_input_async";

    /// <summary>
    /// The question, shown once Codex has accepted it ({"accepted":true}), after the call's output, which clears attention;
    /// a question Codex refused or answered with anything else does not wait for Simon (Codex review of #160).
    /// </summary>
    private ToolCallFinished Accepted(JsonElement payload, ToolCallFinished finished)
    {
        if (question is { } open && open.CallId == finished.ToolCallId)
        {
            if (LineFields.Find(payload, "output") is { ValueKind: JsonValueKind.String } output && SaysAccepted(output.GetString()))
            {
                asks = new AttentionRaised(AttentionKind.QuestionToSimon, open.Text);
            }
            else
            {
                question = null;
            }
        }

        return finished;
    }

    private static bool SaysAccepted(string? output)
    {
        try
        {
            using var document = JsonDocument.Parse(output ?? "");
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("accepted", out var accepted) && accepted.ValueKind == JsonValueKind.True;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Simon's message answers the question.</summary>
    private EventPayload Answered(EventPayload message)
    {
        if (message is MessageAdded { Role: MessageRole.User })
        {
            question = null;
        }

        return message;
    }

    /// <summary>The questions' titles, one per line; arguments that cannot be read still ask Simon something.</summary>
    private static string QuestionText(string? arguments)
    {
        try
        {
            using var document = JsonDocument.Parse(arguments ?? "{}");
            var titles = document.RootElement.TryGetProperty("questions", out var questions) && questions.ValueKind == JsonValueKind.Array
                ? questions.EnumerateArray()
                    .Select(item => item.ValueKind == JsonValueKind.Object && item.TryGetProperty("title", out var title) && title.ValueKind == JsonValueKind.String ? title.GetString() : null)
                    .OfType<string>().ToList()
                : [];
            return titles.Count > 0 ? string.Join('\n', titles) : UnreadableQuestion;
        }
        catch (JsonException)
        {
            return UnreadableQuestion;
        }
    }

    private const string UnreadableQuestion = "Codex asks you a question.";

    /// <summary>The command's folder; arguments that cannot be read move nothing and are no error.</summary>
    private string? SafeCommandFolder(JsonElement payload)
    {
        try
        {
            return CommandFolder(payload);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The folder a command runs in, or null when the tool call runs no command.</summary>
    private string? CommandFolder(JsonElement payload)
    {
        // The code mode writes JavaScript calling tools.exec_command({…"workdir":"…"}); the older one a function call.
        var name = LineFields.Text(payload, "name", "The tool call");
        if (name == "exec_command")
        {
            var arguments = LineFields.Text(payload, "arguments", "The tool call");
            if (arguments is null)
            {
                return null; // Arguments that cannot be read: nothing is known about its folder.
            }

            using var parsed = JsonDocument.Parse(arguments);
            if (parsed.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null; // Not the arguments of a command: nothing is known about its folder.
            }

            // No workdir: the turn's folder. A workdir that is not text: unknown, so nothing moves.
            return !parsed.RootElement.TryGetProperty("workdir", out var workdir) ? turnDirectory
                : workdir.ValueKind == JsonValueKind.String ? workdir.GetString()
                : null;
        }

        // Only the code-mode tool, exec, calls Codex's command tool; another tool's input runs no command.
        var input = name == "exec" ? LineFields.Text(payload, "input", "The tool call") : null;
        if (input is null)
        {
            return null;
        }

        // No workdir: the turn's folder. One that cannot be read, or no command at all: nothing moves.
        return ExecCommandWorkdir.Find(input) switch
        {
            CommandWorkdir.Folder folder => folder.Path,
            CommandWorkdir.None => turnDirectory,
            _ => null,
        };
    }

    /// <summary>A turn context repeats the model every turn; only a different one is a change.</summary>
    private EventPayload TurnContext(JsonElement payload)
    {
        var turnModel = LineFields.RequiredText(payload, "model", "The turn_context payload");
        turnDirectory = LineFields.Text(payload, "cwd", "The turn_context payload") ?? turnDirectory;
        if (turnModel == model)
        {
            return new IgnoredLine("turn_context");
        }

        var changed = new ModelChanged(turnModel);
        model = turnModel;
        return changed;
    }

    private static EventPayload Message(JsonElement payload)
    {
        var role = LineFields.RequiredText(payload, "role", "The message");
        return role switch
        {
            "user" => Messages.UserText(payload) is { } text
                ? new MessageAdded(MessageRole.User, text)
                : new IgnoredLine("response_item/message"),
            "assistant" => new MessageAdded(MessageRole.Assistant, Messages.AssistantText(payload)),
            "developer" => new IgnoredLine("response_item/message"),
            _ => throw new UnreadableLineException($"The message has an unknown role {role}."),
        };
    }

    private static ToolCallStarted ToolCallStarted(JsonElement payload, string summary) => new(
        LineFields.RequiredText(payload, "call_id", "The tool call"),
        LineFields.RequiredText(payload, "name", "The tool call"),
        summary);

    private static ToolCallFinished ToolCallFinished(JsonElement payload) => new(
        LineFields.RequiredText(payload, "call_id", "The tool output"),
        ToolCalls.ReportsFailure(LineFields.Required(payload, "output", "The tool output")));

    /// <summary>
    /// The increment of the last request. Codex's input count includes cached and cache-written input, so
    /// those are taken out of <see cref="TokenUsage.Input"/>, and the total stays Codex's own total.
    /// </summary>
    private EventPayload TokenCount(JsonElement payload)
    {
        if (LineFields.Find(payload, "info") is not { } info)
        {
            return new IgnoredLine("event_msg/token_count"); // A rate-limit update without usage.
        }

        // A token_count that repeats the running total reports no new usage.
        var total = LineFields.Find(info, "total_token_usage")?.GetRawText();
        if (total is not null && total == lastTotal)
        {
            return new IgnoredLine("event_msg/token_count");
        }

        const string context = "The token_count last_token_usage";
        var last = LineFields.Required(info, "last_token_usage", "The token_count info");
        var input = LineFields.RequiredCount(last, "input_tokens", context);
        var cacheRead = LineFields.Count(last, "cached_input_tokens", context);
        var cacheCreation = LineFields.Count(last, "cache_write_input_tokens", context);
        var used = new TokensUsed(new TokenUsage(
            input - cacheRead - cacheCreation,
            LineFields.RequiredCount(last, "output_tokens", context),
            cacheRead,
            cacheCreation,
            LineFields.Count(last, "reasoning_output_tokens", context)));
        lastTotal = total ?? lastTotal;
        return used;
    }
}
