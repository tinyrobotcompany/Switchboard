namespace Switchboard.Infrastructure.Tests.Codex;

/// <summary>Finds the repository's test/fixtures folder by walking up from the test host's directory.</summary>
internal static class Fixtures
{
    public static string CodexSessionsRoot => Path.Combine(Root(), "codex", "sessions");

    public static IReadOnlyList<string> CodexRollouts() =>
        [.. Directory.EnumerateFiles(CodexSessionsRoot, "rollout-*.jsonl", SearchOption.AllDirectories).Order(StringComparer.Ordinal)];

    private static string Root()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "test", "fixtures");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException($"No test/fixtures folder above {AppContext.BaseDirectory}.");
    }
}
