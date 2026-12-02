using System.Text.Json;

namespace Switchboard.TestSupport;

/// <summary>
/// Reads the project graph from the test host's deps.json, so a declared project reference counts
/// even when the compiler drops it because no type from it is used yet.
/// </summary>
internal static class LayerReferences
{
    /// <summary>The clean-architecture layers, innermost first (ADR-0006).</summary>
    private static readonly string[] LayersInnermostFirst =
    [
        "Switchboard.Domain",
        "Switchboard.Application",
        "Switchboard.Infrastructure",
        "Switchboard.Api",
    ];

    /// <summary>
    /// Returns every Switchboard dependency of <paramref name="layer"/> that is not a more inner layer.
    /// </summary>
    public static IReadOnlyList<string> OutwardReferencesOf(string layer)
    {
        var position = Array.IndexOf(LayersInnermostFirst, layer);
        if (position < 0)
        {
            throw new ArgumentException($"'{layer}' is not a known layer.", nameof(layer));
        }

        var allowed = LayersInnermostFirst.Take(position).ToHashSet(StringComparer.Ordinal);
        return SwitchboardDependenciesOf(layer)
            .Where(dependency => !allowed.Contains(dependency))
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    private static IEnumerable<string> SwitchboardDependenciesOf(string layer)
    {
        using var deps = JsonDocument.Parse(File.ReadAllText(DepsFilePath()));
        foreach (var target in deps.RootElement.GetProperty("targets").EnumerateObject())
        {
            foreach (var library in target.Value.EnumerateObject())
            {
                if (LibraryName(library.Name) != layer)
                {
                    continue;
                }

                if (!library.Value.TryGetProperty("dependencies", out var dependencies))
                {
                    return [];
                }

                return dependencies.EnumerateObject()
                    .Select(dependency => dependency.Name)
                    .Where(name => name.StartsWith("Switchboard.", StringComparison.Ordinal))
                    .ToList();
            }
        }

        throw new InvalidOperationException($"'{layer}' is not in the test host's dependency graph.");
    }

    private static string LibraryName(string nameAndVersion) => nameAndVersion.Split('/')[0];

    private static string DepsFilePath()
    {
        var testAssembly = typeof(LayerReferences).Assembly.GetName().Name;
        var path = Path.Combine(AppContext.BaseDirectory, $"{testAssembly}.deps.json");
        return File.Exists(path) ? path : throw new InvalidOperationException($"No deps.json at {path}.");
    }
}
