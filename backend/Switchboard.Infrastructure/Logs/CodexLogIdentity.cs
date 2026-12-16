using System.Text;
using System.Text.Json;
using Switchboard.Infrastructure.Claude;

namespace Switchboard.Infrastructure.Logs;

/// <summary>Reads only the first rollout line when registering a file. An incomplete header waits for the next scan.</summary>
internal static class CodexLogIdentity
{
    public static SessionLogFile? Identify(SessionLogFile file)
    {
        using var stream = new FileStream(file.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        var text = new StringBuilder();
        while (text.Length < 1024 * 1024)
        {
            var c = reader.Read();
            if (c < 0) return null;
            if (c == '\n') return FromHeader(file, text.ToString());
            text.Append((char)c);
        }
        return file; // Oversized/unsupported metadata remains an ordinary rollout; normal line limits still apply.
    }

    /// <summary>Resolves descendants independently of file enumeration order; missing ancestors and cycles wait.</summary>
    public static SessionLogFile? Resolve(SessionLogFile file, IReadOnlyDictionary<string, SessionLogFile> identities)
    {
        if (file.SubAgent is null) return file;
        var immediate = file.ParentAgentId ?? file.SessionId;
        var parent = immediate;
        var seen = new HashSet<string>(StringComparer.Ordinal) { file.SubAgent.AgentId };
        while (seen.Add(parent) && identities.TryGetValue(parent, out var ancestor))
        {
            if (ancestor.SubAgent is null)
                return file with { SessionId = parent, ParentAgentId = immediate == parent ? null : immediate };
            parent = ancestor.ParentAgentId ?? ancestor.SessionId;
        }
        return null;
    }

    private static SessionLogFile FromHeader(SessionLogFile file, string line)
    {
        try
        {
            using var json = JsonDocument.Parse(line);
            var root = json.RootElement;
            if (Text(root, "type") != "session_meta" || !Object(root, "payload", out var meta)
                || !Object(meta, "source", out var source) || !source.TryGetProperty("subagent", out var subagent)) return file;
            var parent = Text(meta, "parent_thread_id");
            if (subagent.ValueKind == JsonValueKind.Object && Object(subagent, "thread_spawn", out var spawn))
                parent ??= Text(spawn, "parent_thread_id");
            if (!Guid.TryParse(parent, out _) || parent == file.SessionId) return file;
            return file with { SessionId = parent, Kind = SessionLogKind.CodexSubAgent,
                SubAgent = new SubAgentLog(file.SessionId, null, null) };
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { return file; }
    }

    private static bool Object(JsonElement root, string name, out JsonElement value)
    {
        value = default;
        return root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out value) && value.ValueKind == JsonValueKind.Object;
    }

    private static string? Text(JsonElement root, string name) => root.ValueKind == JsonValueKind.Object
        && root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
