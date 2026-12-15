using System.Text.Json;
using System.Text.Json.Nodes;
using Switchboard.Domain.Plans;

namespace Switchboard.Domain.Tests.Plans;

/// <summary>The Plan fixtures in test/fixtures/plan (SWB-085), read for the rule tests.</summary>
internal static class PlanFixtures
{
    public static string PathOf(string relativePath)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var fixtures = Path.Combine(directory.FullName, "test", "fixtures", "plan");
            if (Directory.Exists(fixtures))
            {
                return Path.Combine(fixtures, relativePath);
            }
        }

        throw new DirectoryNotFoundException($"No test/fixtures/plan folder above {AppContext.BaseDirectory}.");
    }

    public static JsonObject Plan(string folder) => JsonNode.Parse(File.ReadAllText(PathOf($"{folder}/plan.json")))!.AsObject();

    public static string[] FilesOf(string folder) => [.. Directory.EnumerateFileSystemEntries(PathOf(folder)).Select(Path.GetFileName)!];

    /// <summary>The standard workflow, version 1, as Switchboard reads it from its copy.</summary>
    public static PlanWorkflow Workflow()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(PathOf("workflows/standard-1.json")));
        var root = document.RootElement;
        return new PlanWorkflow(
            root.GetProperty("name").GetString()!,
            root.GetProperty("version").GetInt32(),
            [.. root.GetProperty("steps").EnumerateArray().Select(s => new WorkflowStep(
                s.GetProperty("id").GetString()!, s.GetProperty("name").GetString()!, s.GetProperty("approval").GetString()))],
            [.. root.GetProperty("approvals").EnumerateArray().Select(a => new WorkflowApproval(
                a.GetProperty("id").GetString()!, a.GetProperty("step").GetString()!, a.GetProperty("what").GetString()!))],
            [.. root.GetProperty("questions").EnumerateArray().Select(q => q.GetProperty("id").GetString()!)]);
    }

    public static JsonElement Element(JsonNode node) => JsonSerializer.SerializeToElement(node);
}
