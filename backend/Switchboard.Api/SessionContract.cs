using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Switchboard.Domain.Sessions;

namespace Switchboard.Api;

/// <summary>
/// The JSON settings of the browser contract (docs/contracts/session-model.md): camel-case names and enum
/// values, nulls included, and each event payload tagged with its <c>type</c>. Kept here so the domain
/// model stays free of serializer details.
/// </summary>
public static class SessionContract
{
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { TagEventPayloads } },
    };

    /// <summary>Every concrete payload type, so a new one joins the contract without a list to update.</summary>
    public static IReadOnlyList<Type> PayloadTypes { get; } =
        [.. typeof(EventPayload).Assembly.GetTypes().Where(t => t.IsSubclassOf(typeof(EventPayload)) && !t.IsAbstract)];

    private static void TagEventPayloads(JsonTypeInfo info)
    {
        if (info.Type != typeof(EventPayload))
        {
            return;
        }

        info.PolymorphismOptions = new JsonPolymorphismOptions { TypeDiscriminatorPropertyName = "type" };
        foreach (var type in PayloadTypes)
        {
            info.PolymorphismOptions.DerivedTypes.Add(new JsonDerivedType(type, JsonNamingPolicy.CamelCase.ConvertName(type.Name)));
        }
    }
}
