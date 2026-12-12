using System.Text.Json;
using Switchboard.Domain.Sessions;
using Switchboard.Infrastructure.Git;

namespace Switchboard.Infrastructure.Claude;

/// <summary>
/// Where a sub-agent's log was found: its id (from <c>agent-&lt;id&gt;.jsonl</c>), and for a workflow agent the run
/// (its folder <c>subagents/workflows/&lt;run&gt;</c>) and the workflow's name, when known.
/// </summary>
public sealed record SubAgentLog
{
    public SubAgentLog(string agentId, string? workflowRunId, string? workflowName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentId);
        AgentId = agentId;
        // Read from folder and file names: a blank one is unknown, never refused (Codex review of #154).
        WorkflowRunId = string.IsNullOrWhiteSpace(workflowRunId) ? null : workflowRunId;
        WorkflowName = string.IsNullOrWhiteSpace(workflowName) ? null : workflowName;
    }

    public string AgentId { get; }
    public string? WorkflowRunId { get; }
    public string? WorkflowName { get; }
}

/// <summary>
/// Turns the lines of one Claude Code sub-agent log into events of that sub-agent of its parent session (issue #30).
/// It reads the lines as a main transcript is read, then adds what only a sub-agent has:
/// <list type="bullet">
/// <item>its description, type, model and workflow phase, from its <c>.meta.json</c> file, read until it is found;</item>
/// <item>its end: a final answer (<c>stop_reason: end_turn</c>), or the report it hands back (a <c>SubagentHandback</c> or
/// <c>StructuredOutput</c> call, or a <c>structured_output</c> attachment).</item>
/// </list>
/// Its title, if it has one, does not rename the parent session. It does no file I/O of its own: the meta file
/// is read through <c>readMeta</c>, which returns its text or null.
/// </summary>
public sealed class ClaudeSubAgentReader
{
    private readonly string sessionId;
    private readonly SubAgentLog log;
    private readonly Func<string?> readMeta;
    private readonly ClaudeTranscriptReader lines;
    private bool described;

    public ClaudeSubAgentReader(string sessionId, SubAgentLog log, Func<string?> readMeta, GitLocator? git = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(readMeta);
        this.sessionId = sessionId;
        this.log = log;
        this.readMeta = readMeta;
        lines = new ClaudeTranscriptReader(sessionId, log.AgentId, git);
    }

    public IReadOnlyList<SessionEvent> Read(string line)
    {
        var events = lines.Read(line)
            .Select(e => e.Payload is TitleChanged ? new SessionEvent(sessionId, log.AgentId, e.Timestamp, line, new IgnoredLine("ai-title")) : e)
            .ToList();
        var timestamp = events.Select(e => e.Timestamp).FirstOrDefault(t => t is not null);
        if (!described && Describe() is { } started)
        {
            described = true;
            events.Insert(0, new SessionEvent(sessionId, log.AgentId, timestamp, line, started));
        }

        if (Ends(line))
        {
            events.Add(new SessionEvent(sessionId, log.AgentId, timestamp, line, new SubAgentFinished()));
        }

        return events;
    }

    /// <summary>
    /// Its description once its meta file can be read, when no line has brought it yet: the log may be read in full
    /// before the meta file is written (Codex review of #154). Empty once it is described.
    /// </summary>
    public IReadOnlyList<SessionEvent> Refresh()
    {
        if (described || Describe() is not { } started)
        {
            return [];
        }

        described = true;
        return [new SessionEvent(sessionId, log.AgentId, null, "", started)];
    }

    private SubAgentStarted? Describe()
    {
        try
        {
            using var meta = JsonDocument.Parse(readMeta() ?? "");
            var root = meta.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("description", out var description)
                || description.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            return new SubAgentStarted(
                description.GetString()!, Text(root, "agentType"), Text(root, "model"), null,
                log.WorkflowRunId, Text(root, "workflowPhase"), log.WorkflowName);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return null; // Not written yet, or being written: read again with the next line.
        }
    }

    /// <summary>A text value, or null when it is missing, blank or not text.</summary>
    private static string? Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()
            : null;

    // The tools with which a sub-agent hands its report back, ending its task.
    private static readonly string[] HandBack = ["SubagentHandback", "StructuredOutput"];

    /// <summary>A reply that calls one of the tools with which a sub-agent hands its report back.</summary>
    private static bool HandsBack(JsonElement message) =>
        message.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array
        && content.EnumerateArray().Any(block => block.ValueKind == JsonValueKind.Object
            && Text(block, "type") == "tool_use" && HandBack.Contains(Text(block, "name")));

    /// <summary>The line with which the sub-agent ends its task. Most lines are not parsed again.</summary>
    private static bool Ends(string line)
    {
        if (!line.Contains("end_turn", StringComparison.Ordinal) && !line.Contains("structured_output", StringComparison.Ordinal)
            && !HandBack.Any(tool => line.Contains(tool, StringComparison.Ordinal)))
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object && (Text(root, "type")) switch
            {
                "assistant" => root.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.Object
                    && (Text(message, "stop_reason") == "end_turn" || HandsBack(message)),
                "attachment" => root.TryGetProperty("attachment", out var attachment) && attachment.ValueKind == JsonValueKind.Object
                    && Text(attachment, "type") == "structured_output",
                _ => false,
            };
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
