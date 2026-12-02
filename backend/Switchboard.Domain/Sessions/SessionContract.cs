using System.Text.Json;
using System.Text.Json.Serialization;

namespace Switchboard.Domain.Sessions;

/// <summary>The JSON settings of the browser contract: camel-case names and enum values, nulls included.</summary>
public static class SessionContract
{
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };
}
