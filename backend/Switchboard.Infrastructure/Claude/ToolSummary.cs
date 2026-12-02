using System.Text.Json;

namespace Switchboard.Infrastructure.Claude;

/// <summary>
/// A short, readable form of a tool call's input: the command for shell tools, the file path for file tools,
/// the pattern for search tools, otherwise empty. First non-blank line only, at most <see cref="MaxLength"/> characters.
/// </summary>
internal static class ToolSummary
{
    public const int MaxLength = 200;

    private static readonly Dictionary<string, string> SummaryField = new(StringComparer.Ordinal)
    {
        ["Bash"] = "command",
        ["PowerShell"] = "command",
        ["Read"] = "file_path",
        ["Write"] = "file_path",
        ["Edit"] = "file_path",
        ["MultiEdit"] = "file_path",
        ["NotebookEdit"] = "notebook_path",
        ["Grep"] = "pattern",
        ["Glob"] = "pattern",
    };

    public static string For(string toolName, JsonElement input)
    {
        if (!SummaryField.TryGetValue(toolName, out var field)
            || input.ValueKind != JsonValueKind.Object
            || !input.TryGetProperty(field, out var value)
            || value.ValueKind != JsonValueKind.String)
        {
            return "";
        }

        var firstLine = value.GetString()!.Split('\n')
            .Select(line => line.TrimEnd('\r'))
            .FirstOrDefault(line => !string.IsNullOrWhiteSpace(line)) ?? "";
        if (firstLine.Length <= MaxLength)
        {
            return firstLine;
        }

        // Never cut a character made of two UTF-16 units in half.
        var length = char.IsHighSurrogate(firstLine[MaxLength - 1]) ? MaxLength - 1 : MaxLength;
        return firstLine[..length];
    }
}
