using System.Text.Json;
using System.Text.RegularExpressions;

namespace Switchboard.Infrastructure.Codex;

/// <summary>Summarises Codex tool calls and decides whether their output reports a failure.</summary>
internal static partial class ToolCalls
{
    private const int MaxSummaryLength = 200;

    // Argument names, most telling first: a command, then a search pattern, then a file path.
    private static readonly string[] SummaryArguments = ["command", "cmd", "pattern", "file_path", "path"];

    /// <summary>The summary of a free-form (custom) tool call, such as <c>exec</c> or <c>apply_patch</c>.</summary>
    public static string SummariseInput(string toolName, string input)
    {
        if (PatchedFile().Match(input) is { Success: true } patch)
        {
            return Shorten(patch.Groups["path"].Value);
        }

        if (ExecCommand().Match(input) is { Success: true } exec)
        {
            return Shorten(UnescapeScriptString(exec.Groups["cmd"].Value));
        }

        return toolName == "exec" ? Shorten(input.TrimStart()) : "";
    }

    /// <summary>The summary of a function tool call, from its JSON arguments.</summary>
    public static string SummariseArguments(string? arguments)
    {
        if (arguments is null || LineFields.ParseObject(arguments) is not { } values)
        {
            return "";
        }

        foreach (var name in SummaryArguments)
        {
            if (LineFields.Find(values, name) is { } value && TextOf(value) is { Length: > 0 } text)
            {
                return Shorten(text);
            }
        }

        return LineFields.Find(values, "input") is { ValueKind: JsonValueKind.String } input
            ? SummariseInput("", input.GetString()!)
            : "";
    }

    /// <summary>True when a tool output reports a non-zero exit code or an unsuccessful result.</summary>
    public static bool ReportsFailure(JsonElement output) => output.ValueKind switch
    {
        JsonValueKind.String => TextReportsFailure(output.GetString()!),
        JsonValueKind.Array => output.EnumerateArray().Any(part =>
            LineFields.Find(part, "text") is { ValueKind: JsonValueKind.String } text && TextReportsFailure(text.GetString()!)),
        JsonValueKind.Object => ObjectReportsFailure(output),
        _ => false,
    };

    /// <param name="strict">True for status written by Codex's tool wrapper, false for a program's own output.</param>
    private static bool TextReportsFailure(string text, bool strict = true)
    {
        if (LineFields.ParseObject(text) is { } result)
        {
            return ObjectReportsFailure(result, strict);
        }

        return ExitCodeLine().Match(text) is { Success: true } exit && exit.Groups["code"].Value != "0";
    }

    private static bool ObjectReportsFailure(JsonElement result, bool strict = true)
    {
        var success = LineFields.Find(result, "success");
        if (strict && success is { ValueKind: not (JsonValueKind.True or JsonValueKind.False) })
        {
            throw new UnreadableLineException("The tool output success is not true or false.");
        }

        if (success is { ValueKind: JsonValueKind.False })
        {
            return true;
        }

        var exitCode = LineFields.Find(result, "exit_code")
            ?? (LineFields.Find(result, "metadata") is { } metadata ? LineFields.Find(metadata, "exit_code") : null);
        var number = 0L;
        if (exitCode is { } code && !(code.ValueKind == JsonValueKind.Number && code.TryGetInt64(out number)))
        {
            if (strict)
            {
                throw new UnreadableLineException("The tool output exit_code is not a whole number.");
            }

            return false;
        }

        if (number != 0)
        {
            return true;
        }

        // The wrapped program's own output is free text: odd status fields there are not a broken log line.
        return LineFields.Find(result, "content") is { ValueKind: JsonValueKind.String } content
            && TextReportsFailure(content.GetString()!, strict: false);
    }

    private static string? TextOf(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString(),
        JsonValueKind.Array => string.Join(' ', value.EnumerateArray().Select(part => part.ToString())),
        _ => null,
    };

    private static string Shorten(string text)
    {
        var firstLine = text.Split('\n', 2)[0].TrimEnd('\r');
        return firstLine.Length <= MaxSummaryLength ? firstLine : firstLine[..MaxSummaryLength];
    }

    private static string UnescapeScriptString(string literal)
    {
        try
        {
            return JsonSerializer.Deserialize<string>($"\"{literal}\"") ?? literal;
        }
        catch (JsonException)
        {
            return literal;
        }
    }

    [GeneratedRegex(@"^\*\*\* (?:Update|Add|Delete) File: (?<path>.+)$", RegexOptions.Multiline)]
    private static partial Regex PatchedFile();

    [GeneratedRegex(@"exec_command\(\s*\{\s*cmd\s*:\s*""(?<cmd>(?:[^""\\]|\\.)*)""")]
    private static partial Regex ExecCommand();

    [GeneratedRegex(@"\AExit code: (?<code>-?\d+)")]
    private static partial Regex ExitCodeLine();
}
