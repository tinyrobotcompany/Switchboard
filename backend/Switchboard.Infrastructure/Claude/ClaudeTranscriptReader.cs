using System.Globalization;
using System.Text.Json;
using Switchboard.Domain.Sessions;
using Switchboard.Infrastructure.Git;

namespace Switchboard.Infrastructure.Claude;

/// <summary>
/// Turns the lines of one Claude Code main-session transcript (<c>~/.claude/projects/&lt;folder&gt;/&lt;id&gt;.jsonl</c>)
/// into session events, one line at a time and in file order. It does no file I/O and never throws on
/// input: a line it cannot read becomes an <see cref="UnrecognisedLine"/> and leaves its state unchanged.
/// Sub-agent (sidechain) lines are ignored here: each sub-agent is read from its own file (<see cref="ClaudeSubAgentReader"/>).
/// </summary>
public sealed class ClaudeTranscriptReader
{
    private readonly string sessionId;
    private readonly string? agentId;
    private readonly HashSet<string> countedMessages = new(StringComparer.Ordinal);
    private readonly GitLocator git;
    private ReaderState state = ReaderState.Initial;

    public ClaudeTranscriptReader(string sessionId, GitLocator? git = null)
        : this(sessionId, null, git)
    {
    }

    /// <summary>Reads the log of the sub-agent <paramref name="agentId"/>, whose lines are all sidechain lines.</summary>
    internal ClaudeTranscriptReader(string sessionId, string? agentId, GitLocator? git)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        this.sessionId = sessionId;
        this.agentId = agentId;
        this.git = git ?? new GitLocator();
    }

    public IReadOnlyList<SessionEvent> Read(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (string.IsNullOrWhiteSpace(line))
        {
            return Unrecognised(line, null, "empty line");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(line);
        }
        catch (JsonException ex)
        {
            return Unrecognised(line, null, $"invalid JSON: {ex.Message}");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return Unrecognised(line, null, "not a JSON object");
            }

            var timestamp = TimestampOf(root);
            try
            {
                var interpreter = new ClaudeLineInterpreter(state, countedMessages, git, readSidechain: agentId is not null);
                var events = interpreter.Interpret(root)
                    .Select(payload => payload is AgentPayload forAgent
                        ? new SessionEvent(sessionId, forAgent.AgentId, timestamp, line, forAgent.Payload)
                        : new SessionEvent(sessionId, agentId, timestamp, line, payload))
                    .ToList();
                state = interpreter.State;
                if (interpreter.CountedMessage is { } messageId)
                {
                    countedMessages.Add(messageId);
                }

                return events;
            }
            catch (Exception ex) when (IsInputError(ex))
            {
                return Unrecognised(line, timestamp, ex.Message);
            }
        }
    }

    private SessionEvent[] Unrecognised(string line, DateTimeOffset? timestamp, string reason) =>
        [new SessionEvent(sessionId, agentId, timestamp, line, new UnrecognisedLine(reason))];

    /// <summary>The errors a malformed line can cause: wrong JSON shapes, missing fields, refused payload values.</summary>
    private static bool IsInputError(Exception ex) =>
        ex is UnreadableLineException or ArgumentException or InvalidOperationException
            or KeyNotFoundException or FormatException or JsonException;

    private static DateTimeOffset? TimestampOf(JsonElement root) =>
        root.TryGetProperty("timestamp", out var value)
        && value.ValueKind == JsonValueKind.String
        && DateTimeOffset.TryParse(value.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time)
            ? time
            : null;
}

/// <summary>What the reader remembers between lines of the main session.</summary>
/// <param name="Background">The sub-agents the agent awaits in the background, by id. Shells are tracked independently.</param>
/// <param name="Announced">Sub-agent waits already reported as a running Background tool at a turn's end.</param>
/// <param name="Stopping">The agent's calls that stop one of them, by call id: it ends when the call succeeds.</param>
internal sealed record ReaderState(
    bool Started, string? WorkingDirectory, string? GitBranch, string? Model, string? Repository = null,
    System.Collections.Immutable.ImmutableDictionary<string, string>? Background = null,
    System.Collections.Immutable.ImmutableHashSet<string>? Announced = null,
    System.Collections.Immutable.ImmutableDictionary<string, string>? Stopping = null,
    System.Collections.Immutable.ImmutableDictionary<string, string>? ShellCommands = null,
    System.Collections.Immutable.ImmutableHashSet<string>? Shells = null)
{
    public static readonly ReaderState Initial = new(false, null, null, null);
}

/// <summary>A line is well-formed JSON but not something the reader can interpret.</summary>
internal sealed class UnreadableLineException(string reason) : Exception(reason);
