using System.Text.Json;

namespace Switchboard.Infrastructure.Codex;

/// <summary>Picks the text a person typed or the model wrote out of a Codex message item.</summary>
internal static class Messages
{
    // Context Codex injects as user messages, for logs that carry no provenance.
    private static readonly string[] InjectedMarkers = ["<environment_context>", "<user_instructions>", "# AGENTS.md instructions"];

    /// <summary>The user's own text, or null when every part was injected by Codex.</summary>
    public static string? UserText(JsonElement message)
    {
        var parts = TextParts(message);
        var provenance = Provenance(message);
        var typed = provenance is null
            ? parts.Where(part => !InjectedMarkers.Any(marker => part.TrimStart().StartsWith(marker, StringComparison.Ordinal)))
            : parts.Where((_, index) => index < provenance.Count && provenance[index] == "user");
        var kept = typed.ToList();
        return kept.Count == 0 ? null : string.Join('\n', kept);
    }

    public static string AssistantText(JsonElement message) => string.Join('\n', TextParts(message));

    private static List<string> TextParts(JsonElement message) =>
        LineFields.Find(message, "content") is { ValueKind: JsonValueKind.Array } content
            ? [.. content.EnumerateArray().Select(part => LineFields.Text(part, "text", "message content") ?? "")]
            : [];

    /// <summary>Who supplied each content part, when the log says so.</summary>
    private static List<string?>? Provenance(JsonElement message) =>
        LineFields.Find(message, "internal_chat_message_metadata_passthrough") is { } metadata
        && LineFields.Find(metadata, "content_item_metadata") is { ValueKind: JsonValueKind.Array } items
            ? [.. items.EnumerateArray().Select(item =>
                LineFields.Find(item, "provenance") is { } provenance ? LineFields.Text(provenance, "type", "provenance") : null)]
            : null;
}
