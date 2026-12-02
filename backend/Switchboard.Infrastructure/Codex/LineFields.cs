using System.Text.Json;

namespace Switchboard.Infrastructure.Codex;

/// <summary>A line lacks a field the reader needs, or a field has the wrong kind.</summary>
internal sealed class UnreadableLineException(string reason) : Exception(reason);

/// <summary>Reads fields of a rollout line, turning a missing or mistyped field into an <see cref="UnreadableLineException"/>.</summary>
internal static class LineFields
{
    public static JsonElement Required(JsonElement parent, string name, string context) =>
        Find(parent, name) ?? throw new UnreadableLineException($"{context} has no {name}.");

    public static string RequiredText(JsonElement parent, string name, string context) =>
        Text(parent, name, context) ?? throw new UnreadableLineException($"{context} has no {name}.");

    /// <summary>The string value, or null when the field is missing or null.</summary>
    public static string? Text(JsonElement parent, string name, string context) =>
        Find(parent, name) is not { } value
            ? null
            : value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : throw new UnreadableLineException($"{context} {name} is not a string.");

    public static long RequiredCount(JsonElement parent, string name, string context) =>
        Find(parent, name) is null ? throw new UnreadableLineException($"{context} has no {name}.") : Count(parent, name, context);

    /// <summary>The whole number, or 0 when the field is missing or null.</summary>
    public static long Count(JsonElement parent, string name, string context) =>
        Find(parent, name) is not { } value
            ? 0
            : value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number)
                ? number
                : throw new UnreadableLineException($"{context} {name} is not a whole number.");

    /// <summary>The field when <paramref name="parent"/> is an object holding a non-null value for it.</summary>
    public static JsonElement? Find(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object
        && parent.TryGetProperty(name, out var value)
        && value.ValueKind != JsonValueKind.Null
            ? value
            : null;

    /// <summary>Parses <paramref name="text"/> as a JSON object, or returns null when it is not one.</summary>
    public static JsonElement? ParseObject(string text)
    {
        try
        {
            using var document = JsonDocument.Parse(text);
            return document.RootElement.ValueKind == JsonValueKind.Object ? document.RootElement.Clone() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
