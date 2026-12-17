using System.Buffers;
using System.Text.Json;
using Switchboard.Domain.Sessions;

namespace Switchboard.Domain.Plans;

/// <summary>
/// PSEC-04: the secret masking used for session text (<see cref="SecretMask"/>), applied to every string value of a
/// plan file before Switchboard shows it. Property names, numbers, booleans and nulls are kept as they are. Identifiers
/// are masked too, but a plan whose identifier the mask would change is refused instead (<see cref="HasSecretIdentifier"/>),
/// so what is shown never holds a key and always names itself, its steps and its outputs as written.
/// </summary>
public static class PlanText
{
    /// <summary>Properties whose values plan-state.schema.json limits to an identifier pattern, wherever they appear.</summary>
    private static readonly HashSet<string> Identifiers = ["id", "step", "approval", "target", "file", "terminal"];
    public static JsonElement Masked(JsonElement plan) => Masked(plan, kept: new HashSet<string>());

    /// <summary>
    /// Masks every string except those at the given paths, which the caller's schema fixes to a pattern or a list, so the
    /// mask can never change them (APB4). A path names each property from the root, with <c>*</c> for any item of a
    /// list (<c>/layers/*/proposal</c>): a free-text value elsewhere with the same name is still masked.
    /// </summary>
    public static JsonElement Masked(JsonElement value, IReadOnlySet<string> kept)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            Write(writer, value, kept, path: "");
        }

        using var document = JsonDocument.Parse(buffer.WrittenMemory);
        return document.RootElement.Clone();
    }

    /// <summary>Whether an identifier holds what the mask would hide: such a plan is refused, not shown changed.</summary>
    public static bool HasSecretIdentifier(JsonElement value, bool isIdentifier = false, string? parent = null) => value.ValueKind switch
    {
        JsonValueKind.String => isIdentifier && SecretMask.Hide(value.GetString()) != value.GetString(),
        JsonValueKind.Array => value.EnumerateArray().Any(item =>
            HasSecretIdentifier(item, isIdentifier || (parent == "outputs" && item.ValueKind == JsonValueKind.String), parent)),
        JsonValueKind.Object => value.EnumerateObject().Any(property =>
            HasSecretIdentifier(property.Value, IsIdentifier(parent, property.Name), property.Name)),
        _ => false,
    };

    private static void Write(Utf8JsonWriter writer, JsonElement value, IReadOnlySet<string> kept, string path)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in value.EnumerateObject())
                {
                    writer.WritePropertyName(property.Name);
                    Write(writer, property.Value, kept, $"{path}/{property.Name}");
                }

                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in value.EnumerateArray())
                {
                    Write(writer, item, kept, $"{path}/*");
                }

                writer.WriteEndArray();
                break;
            case JsonValueKind.String:
                writer.WriteStringValue(kept.Contains(path) ? value.GetString() : SecretMask.Hide(value.GetString()));
                break;
            default:
                value.WriteTo(writer);
                break;
        }
    }

    // The outputs an approval wait names (strings in a list called outputs) are output ids too.
    private static bool IsIdentifier(string? parent, string name) =>
        Identifiers.Contains(name) || (parent == "workflow" && name == "name");
}
