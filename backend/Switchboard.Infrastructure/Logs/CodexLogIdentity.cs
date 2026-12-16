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
        catch (JsonException) { return file; }
    }

    private static bool Object(JsonElement root, string name, out JsonElement value)
    {
        value = default;
        return root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out value) && value.ValueKind == JsonValueKind.Object;
    }

    private static string? Text(JsonElement root, string name) => root.ValueKind == JsonValueKind.Object
        && root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
