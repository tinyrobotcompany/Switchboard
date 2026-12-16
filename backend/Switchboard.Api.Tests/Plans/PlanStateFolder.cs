using System.Text.Json.Nodes;

namespace Switchboard.Api.Tests.Plans;

/// <summary>
/// A throwaway Switchboard state folder under the repository's ignored <c>.artifacts/</c>, never /tmp, with plans
/// copied from test/fixtures/plan. Deleted at the end of the test.
/// </summary>
public sealed class PlanStateFolder : IDisposable
{
    public PlanStateFolder()
    {
        Root = Path.Combine(RepositoryRoot(), ".artifacts", "tmp", "plan-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Plans);
    }

    public string Root { get; }

    public string Plans => Path.Combine(Root, "plans");

    public string Workflows => Path.Combine(Plans, "_workflows");

    public static string Fixture(string relativePath) => Path.Combine(RepositoryRoot(), "test", "fixtures", "plan", relativePath);

    public string PlanFile(string id) => Path.Combine(Plans, id, "plan.json");

    /// <summary>Copies a fixture plan folder to <c>plans/&lt;id&gt;</c>, and the standard workflow copy beside it.</summary>
    public string AddFixture(string fixture, string? id = null)
    {
        id ??= (string)JsonNode.Parse(File.ReadAllText(Fixture($"{fixture}/plan.json")))!["id"]!;
        CopyFolder(Fixture(fixture), Path.Combine(Plans, id));
        AddWorkflow();
        return id;
    }

    public void AddWorkflow()
    {
        Directory.CreateDirectory(Workflows);
        File.Copy(Fixture("workflows/standard-1.json"), Path.Combine(Workflows, "standard-1.json"), overwrite: true);
    }

    public JsonObject ReadPlan(string id) => JsonNode.Parse(File.ReadAllText(PlanFile(id)))!.AsObject();

    /// <summary>Replaces plan.json as the planner does: a temporary file, then a rename.</summary>
    public void WritePlan(string id, string text)
    {
        var temporary = PlanFile(id) + ".tmp";
        File.WriteAllText(temporary, text);
        File.Move(temporary, PlanFile(id), overwrite: true);
    }

    public void WritePlan(string id, JsonObject plan) => WritePlan(id, plan.ToJsonString());

    /// <summary>Writes the plan's start.json as Switchboard does when it starts the plan, naming its planner's terminal.</summary>
    public void WriteStart(string id, string terminal) => File.WriteAllText(Path.Combine(Plans, id, "start.json"),
        $$"""{"idea":"x","repository":{"path":"/p","name":null,"isNew":true},"agent":"claudeCode","terminal":"{{terminal}}"}""");

    public void Dispose()
    {
        if (Directory.Exists(Root))
        {
            Directory.Delete(Root, recursive: true);
        }
    }

    private static void CopyFolder(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "test", "fixtures", "plan")))
            {
                return directory.FullName;
            }
        }

        throw new DirectoryNotFoundException($"No repository above {AppContext.BaseDirectory}.");
    }
}
