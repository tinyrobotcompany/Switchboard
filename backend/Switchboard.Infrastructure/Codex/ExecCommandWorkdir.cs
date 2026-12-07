using System.Text.Json;

namespace Switchboard.Infrastructure.Codex;

/// <summary>What a command says about its folder: nothing, a folder, or a folder that cannot be read.</summary>
internal abstract record CommandWorkdir
{
    public sealed record None : CommandWorkdir;

    public sealed record Folder(string Path) : CommandWorkdir;

    public sealed record Unreadable : CommandWorkdir;
}

/// <summary>
/// Reads the <c>workdir</c> key of the last top-level <c>tools.exec_command({…})</c> call in Codex's code-mode
/// JavaScript. A call written inside a string or a comment is only text, and one inside a block (<c>if</c>, a loop, a
/// function) may never run, so neither counts. It scans the argument object itself, skipping over string values and nested objects, so text inside a command
/// (<c>cmd:"echo {workdir:x}"</c>) or a nested object's key never counts as the command's own folder.
/// </summary>
internal static class ExecCommandWorkdir
{
    private const string Call = "tools.exec_command("; // How the code mode calls Codex's command tool.

    /// <summary>What the last call says about its folder, or null when the code calls no command.</summary>
    public static CommandWorkdir? Find(string input)
    {
        var call = LastCall(input);
        if (call < 0)
        {
            return null;
        }

        var position = SkipSpace(input, call + Call.Length);
        return position < input.Length && input[position] == '{'
            ? ReadObject(input, position)
            : new CommandWorkdir.Unreadable(); // Arguments built elsewhere: the folder is unknown.
    }

    /// <summary>Where the last <c>tools.exec_command(</c> outside strings, comments and blocks starts, or -1.</summary>
    private static int LastCall(string input)
    {
        var last = -1;
        var blocks = 0;
        var position = 0;
        while (position < input.Length)
        {
            if (IsQuote(input[position]))
            {
                position = ReadString(input, position).End;
            }
            else if (input.AsSpan(position).StartsWith("//", StringComparison.Ordinal))
            {
                var end = input.IndexOf('\n', position);
                position = end < 0 ? input.Length : end + 1;
            }
            else if (input.AsSpan(position).StartsWith("/*", StringComparison.Ordinal))
            {
                var end = input.IndexOf("*/", position + 2, StringComparison.Ordinal);
                position = end < 0 ? input.Length : end + 2;
            }
            else if (input.AsSpan(position).StartsWith(Call, StringComparison.Ordinal))
            {
                last = blocks == 0 ? position : last;
                position += Call.Length;
            }
            else
            {
                blocks += input[position] switch { '{' => 1, '}' => -1, _ => 0 };
                position++;
            }
        }

        return last;
    }

    private static CommandWorkdir ReadObject(string input, int start)
    {
        var depth = 0;
        var expectingKey = false;
        var position = start;
        while (position < input.Length)
        {
            var c = input[position];
            if (depth == 1 && expectingKey && (IsQuote(c) || IsIdentifierStart(c)))
            {
                var (key, afterKey) = IsQuote(c) ? ReadString(input, position) : ReadIdentifier(input, position);
                var colon = SkipSpace(input, afterKey);
                if (key is null || colon >= input.Length || input[colon] != ':')
                {
                    return new CommandWorkdir.Unreadable();
                }

                if (key == "workdir")
                {
                    return ReadValue(input, SkipSpace(input, colon + 1));
                }

                expectingKey = false;
                position = colon + 1;
                continue;
            }

            if (IsQuote(c))
            {
                var (_, afterString) = ReadString(input, position);
                position = afterString;
                continue;
            }

            switch (c)
            {
                case '{' or '[' or '(':
                    depth++;
                    expectingKey = depth == 1;
                    break;
                case '}' or ']' or ')':
                    depth--;
                    if (depth == 0)
                    {
                        return new CommandWorkdir.None();
                    }

                    break;
                case ',' when depth == 1:
                    expectingKey = true;
                    break;
            }

            position++;
        }

        return new CommandWorkdir.Unreadable(); // The object never closes.
    }

    /// <summary>A double-quoted value is read as JSON text; any other value leaves the folder unknown.</summary>
    private static CommandWorkdir ReadValue(string input, int position)
    {
        if (position >= input.Length || input[position] != '"')
        {
            return new CommandWorkdir.Unreadable();
        }

        var (_, end) = ReadString(input, position);
        try
        {
            return JsonSerializer.Deserialize<string>(input[position..end]) is { Length: > 0 } path
                ? new CommandWorkdir.Folder(path)
                : new CommandWorkdir.Unreadable();
        }
        catch (JsonException)
        {
            return new CommandWorkdir.Unreadable();
        }
    }

    /// <summary>A quoted string from its opening quote: its content and the position after its closing quote.</summary>
    private static (string? Content, int End) ReadString(string input, int start)
    {
        var quote = input[start];
        for (var position = start + 1; position < input.Length; position++)
        {
            if (input[position] == '\\')
            {
                position++;
            }
            else if (input[position] == quote)
            {
                return (input[(start + 1)..position], position + 1);
            }
        }

        return (null, input.Length);
    }

    private static (string? Content, int End) ReadIdentifier(string input, int start)
    {
        var end = start;
        while (end < input.Length && (char.IsLetterOrDigit(input[end]) || input[end] is '_' or '$'))
        {
            end++;
        }

        return (input[start..end], end);
    }

    private static int SkipSpace(string input, int position)
    {
        while (position < input.Length && char.IsWhiteSpace(input[position]))
        {
            position++;
        }

        return position;
    }

    private static bool IsQuote(char c) => c is '"' or '\'' or '`';

    private static bool IsIdentifierStart(char c) => char.IsLetter(c) || c is '_' or '$';
}
