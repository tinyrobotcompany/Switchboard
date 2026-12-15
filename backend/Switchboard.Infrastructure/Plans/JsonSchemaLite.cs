using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Switchboard.Infrastructure.Plans;

/// <summary>
/// A small JSON Schema (draft 2020-12) checker for the Plan file contracts, the .NET twin of
/// .github/scripts/json-schema-lite.mjs: it supports only the keywords those schemas use, and refuses a schema that
/// uses any other, so no rule is ever skipped in silence. <see cref="Problems"/> lists "path: problem" strings that
/// name rules, never the checked content.
/// </summary>
internal sealed class JsonSchemaLite
{
    private static readonly HashSet<string> Notes = ["$schema", "$id", "title", "description", "$comment", "$defs"];
    private static readonly HashSet<string> Rules =
    [
        "type", "enum", "const", "pattern", "minLength", "maxLength", "minimum", "maximum", "format", "required",
        "properties", "additionalProperties", "items", "minItems", "maxItems", "uniqueItems", "$ref", "oneOf",
    ];

    private static readonly TimeSpan PatternTimeout = TimeSpan.FromMilliseconds(250);

    private static readonly Regex DateTimeText = new(
        @"\A([0-9]{4})-([0-9]{2})-([0-9]{2})T([0-9]{2}):([0-9]{2}):([0-9]{2})(\.[0-9]+)?(Z|[+-]([0-9]{2}):([0-9]{2}))\z",
        RegexOptions.CultureInvariant, PatternTimeout);

    private readonly JsonElement root;
    private readonly Dictionary<string, Regex> patterns = new(StringComparer.Ordinal);

    public JsonSchemaLite(JsonElement schema)
    {
        root = schema.Clone();
        CheckSchema(root);
    }

    public IReadOnlyList<string> Problems(JsonElement value)
    {
        var problems = new List<string>();
        Check(root, value, "", problems);
        return problems;
    }

    private void CheckSchema(JsonElement schema)
    {
        foreach (var keyword in schema.EnumerateObject())
        {
            if (!Notes.Contains(keyword.Name) && !Rules.Contains(keyword.Name))
            {
                throw new NotSupportedException($"unsupported keyword \"{keyword.Name}\"");
            }
        }

        if (schema.TryGetProperty("format", out var format) && format.GetString() != "date-time")
        {
            throw new NotSupportedException($"unsupported format \"{format}\"");
        }

        if (schema.TryGetProperty("$ref", out var reference))
        {
            _ = Resolve(reference.GetString()!);
        }

        if (schema.TryGetProperty("pattern", out var pattern))
        {
            patterns[pattern.GetString()!] = new Regex(AsInJavaScript(pattern.GetString()!), RegexOptions.CultureInvariant, PatternTimeout);
        }

        foreach (var name in new[] { "properties", "$defs" })
        {
            if (schema.TryGetProperty(name, out var children))
            {
                foreach (var child in children.EnumerateObject())
                {
                    CheckSchema(child.Value);
                }
            }
        }

        if (schema.TryGetProperty("oneOf", out var options))
        {
            foreach (var option in options.EnumerateArray())
            {
                CheckSchema(option);
            }
        }

        if (schema.TryGetProperty("items", out var items))
        {
            CheckSchema(items);
        }

        if (schema.TryGetProperty("additionalProperties", out var additional) && additional.ValueKind == JsonValueKind.Object)
        {
            CheckSchema(additional);
        }
    }

    /// <summary>
    /// The pattern as JavaScript reads it: <c>$</c> only at the very end (in .NET it also matches before a final line
    /// break) and <c>\d</c> only ASCII digits (in .NET it matches any Unicode digit).
    /// </summary>
    private static string AsInJavaScript(string pattern)
    {
        var result = new System.Text.StringBuilder();
        var inClass = false;
        for (var i = 0; i < pattern.Length; i++)
        {
            var c = pattern[i];
            if (c == '\\' && i + 1 < pattern.Length)
            {
                var next = pattern[++i];
                result.Append(next == 'd' ? (inClass ? "0-9" : "[0-9]") : $"\\{next}");
                continue;
            }

            inClass = c == '[' || (inClass && c != ']');
            result.Append(c == '$' && !inClass ? @"\z" : c.ToString());
        }

        return result.ToString();
    }

    private JsonElement Resolve(string reference)
    {
        const string prefix = "#/$defs/";
        return reference.StartsWith(prefix, StringComparison.Ordinal)
            && root.TryGetProperty("$defs", out var defs)
            && defs.TryGetProperty(reference[prefix.Length..], out var target)
                ? target
                : throw new NotSupportedException($"unsupported $ref \"{reference}\"");
    }

    private void Check(JsonElement schema, JsonElement value, string path, List<string> problems)
    {
        var at = path.Length == 0 ? "/" : path;
        if (schema.TryGetProperty("$ref", out var reference))
        {
            Check(Resolve(reference.GetString()!), value, path, problems);
        }

        if (schema.TryGetProperty("oneOf", out var options))
        {
            var matches = options.EnumerateArray().Count(option => IsValid(option, value, path));
            if (matches != 1)
            {
                problems.Add($"{at}: must match exactly one of {options.GetArrayLength()} shapes (matches {matches})");
            }
        }

        if (schema.TryGetProperty("type", out var type) && !Types(type).Any(t => IsType(value, t)))
        {
            problems.Add($"{at}: must be {string.Join(" or ", Types(type))}");
            return;
        }

        if (schema.TryGetProperty("enum", out var allowed) && !allowed.EnumerateArray().Any(option => JsonElement.DeepEquals(option, value)))
        {
            problems.Add($"{at}: must be one of the allowed values");
        }

        if (schema.TryGetProperty("const", out var constant) && !JsonElement.DeepEquals(constant, value))
        {
            problems.Add($"{at}: must be {constant.GetRawText()}");
        }

        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                CheckString(schema, value.GetString()!, at, problems);
                break;
            case JsonValueKind.Number:
                CheckNumber(schema, value.GetDouble(), at, problems);
                break;
            case JsonValueKind.Object:
                CheckObject(schema, value, path, problems);
                break;
            case JsonValueKind.Array:
                CheckArray(schema, value, path, problems);
                break;
        }
    }

    private bool IsValid(JsonElement schema, JsonElement value, string path)
    {
        var problems = new List<string>();
        Check(schema, value, path, problems);
        return problems.Count == 0;
    }

    private void CheckString(JsonElement schema, string text, string at, List<string> problems)
    {
        if (schema.TryGetProperty("pattern", out var pattern) && !patterns[pattern.GetString()!].IsMatch(text))
        {
            problems.Add($"{at}: must match {pattern.GetString()}");
        }

        var length = text.EnumerateRunes().Count();
        if (schema.TryGetProperty("minLength", out var min) && length < min.GetInt32())
        {
            problems.Add($"{at}: is shorter than {min.GetInt32()}");
        }

        if (schema.TryGetProperty("maxLength", out var max) && length > max.GetInt32())
        {
            problems.Add($"{at}: is longer than {max.GetInt32()}");
        }

        if (schema.TryGetProperty("format", out _) && !IsDateTime(text))
        {
            problems.Add($"{at}: must be a date-time");
        }
    }

    private static void CheckNumber(JsonElement schema, double number, string at, List<string> problems)
    {
        if (schema.TryGetProperty("minimum", out var min) && number < min.GetDouble())
        {
            problems.Add($"{at}: is less than {min.GetDouble()}");
        }

        if (schema.TryGetProperty("maximum", out var max) && number > max.GetDouble())
        {
            problems.Add($"{at}: is more than {max.GetDouble()}");
        }
    }

    private void CheckObject(JsonElement schema, JsonElement value, string path, List<string> problems)
    {
        if (schema.TryGetProperty("required", out var required))
        {
            foreach (var name in required.EnumerateArray().Select(n => n.GetString()!).Where(n => !value.TryGetProperty(n, out _)))
            {
                problems.Add($"{path}/{name}: is required");
            }
        }

        var properties = schema.TryGetProperty("properties", out var known) ? known : default;
        var additional = schema.TryGetProperty("additionalProperties", out var more) ? more : default;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in value.EnumerateObject())
        {
            var at = $"{path}/{property.Name}";
            if (!seen.Add(property.Name))
            {
                problems.Add($"{at}: appears twice");
            }
            else if (properties.ValueKind == JsonValueKind.Object && properties.TryGetProperty(property.Name, out var rule))
            {
                Check(rule, property.Value, at, problems);
            }
            else if (additional.ValueKind == JsonValueKind.False)
            {
                problems.Add($"{at}: is not allowed");
            }
            else if (additional.ValueKind == JsonValueKind.Object)
            {
                Check(additional, property.Value, at, problems);
            }
        }
    }

    private void CheckArray(JsonElement schema, JsonElement value, string path, List<string> problems)
    {
        var at = path.Length == 0 ? "/" : path;
        var count = value.GetArrayLength();
        if (schema.TryGetProperty("minItems", out var min) && count < min.GetInt32())
        {
            problems.Add($"{at}: has fewer than {min.GetInt32()} items");
        }

        if (schema.TryGetProperty("maxItems", out var max) && count > max.GetInt32())
        {
            problems.Add($"{at}: has more than {max.GetInt32()} items");
            return; // Not worth checking each item of a list already too long.
        }

        var items = value.EnumerateArray().ToList();
        if (schema.TryGetProperty("uniqueItems", out var unique) && unique.GetBoolean()
            && items.Where((item, i) => items.Take(i).Any(earlier => JsonElement.DeepEquals(earlier, item))).Any())
        {
            problems.Add($"{at}: items are not unique");
        }

        if (schema.TryGetProperty("items", out var rule))
        {
            for (var i = 0; i < items.Count; i++)
            {
                Check(rule, items[i], $"{path}/{i}", problems);
            }
        }
    }

    private static IEnumerable<string> Types(JsonElement type) =>
        type.ValueKind == JsonValueKind.Array ? type.EnumerateArray().Select(t => t.GetString()!) : [type.GetString()!];

    private static bool IsType(JsonElement value, string type) => type switch
    {
        "null" => value.ValueKind == JsonValueKind.Null,
        "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        "string" => value.ValueKind == JsonValueKind.String,
        "object" => value.ValueKind == JsonValueKind.Object,
        "array" => value.ValueKind == JsonValueKind.Array,
        "number" => value.ValueKind == JsonValueKind.Number,
        "integer" => value.ValueKind == JsonValueKind.Number && double.IsInteger(value.GetDouble()),
        _ => false,
    };

    /// <summary>An RFC 3339 date-time whose date exists and whose time and offset are in range (a leap second is :60).</summary>
    private static bool IsDateTime(string text)
    {
        var match = DateTimeText.Match(text);
        if (!match.Success)
        {
            return false;
        }

        int Part(int group) => int.Parse(match.Groups[group].Value, NumberStyles.None, CultureInfo.InvariantCulture);
        var (year, month, day) = (Part(1), Part(2), Part(3));
        var offsetOk = match.Groups[8].Value == "Z" || (Part(9) <= 23 && Part(10) <= 59);
        return year >= 1 && month is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(year, month)
            && Part(4) <= 23 && Part(5) <= 59 && Part(6) <= 60 && offsetOk;
    }
}
