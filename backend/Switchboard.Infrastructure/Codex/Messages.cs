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
        if (provenance is not null && parts.Any(part => part.Index >= provenance.Count || provenance[part.Index] is null))
        {
            // Incomplete metadata cannot say who wrote a part, so the line is not guessed at.
            throw new UnreadableLineException("The message provenance does not name the source of every text part.");
        }

        var typed = provenance is null
            ? parts.Where(part => !InjectedMarkers.Any(marker => part.Text.TrimStart().StartsWith(marker, StringComparison.Ordinal)))
            : parts.Where(part => provenance[part.Index] == "user");
        var kept = typed.Select(part => part.Text).ToList();
        return kept.Count == 0 ? null : string.Join('\n', kept);
    }

    public static string AssistantText(JsonElement message) => string.Join('\n', TextParts(message).Select(part => part.Text));

    /// <summary>
    /// The text parts with their position in the content list (provenance is listed per position). The
    /// content must be a list and every text part must carry its text; other parts, such as images, are skipped.
    /// </summary>
    private static List<(int Index, string Text)> TextParts(JsonElement message)
    {
        var content = LineFields.Required(message, "content", "The message");
        if (content.ValueKind != JsonValueKind.Array)
        {
            throw new UnreadableLineException("The message content is not a list.");
        }

        var parts = new List<(int Index, string Text)>();
        var index = 0;
        foreach (var part in content.EnumerateArray())
        {
            if (LineFields.Text(part, "type", "The message content part") is "input_text" or "output_text")
            {
                parts.Add((index, LineFields.RequiredText(part, "text", "The message text part")));
            }

            index++;
        }

        return parts;
    }

    /// <summary>
    /// Who supplied each content part, or null when the log does not say. Metadata that is present but has the
    /// wrong shape makes the line unreadable rather than falling back to guessing from the text.
    /// </summary>
    private static List<string?>? Provenance(JsonElement message)
    {
        if (LineFields.Find(message, "internal_chat_message_metadata_passthrough") is not { } metadata)
        {
            return null;
        }

        if (metadata.ValueKind != JsonValueKind.Object)
        {
            throw new UnreadableLineException("The message metadata is not an object.");
        }

        if (LineFields.Find(metadata, "content_item_metadata") is not { } items)
        {
            return null;
        }

        if (items.ValueKind != JsonValueKind.Array)
        {
            throw new UnreadableLineException("The message content_item_metadata is not a list.");
        }

        return [.. items.EnumerateArray().Select(item =>
            LineFields.Find(item, "provenance") is { } provenance ? LineFields.Text(provenance, "type", "provenance") : null)];
    }
}
