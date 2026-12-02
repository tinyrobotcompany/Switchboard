namespace Switchboard.Infrastructure.Tests.Claude;

/// <summary>Finds the repository's test/fixtures folder by walking up from the test host's directory.</summary>
internal static class FixtureFiles
{
    public static string PathOf(string relativePath)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var fixtures = Path.Combine(directory.FullName, "test", "fixtures");
            if (Directory.Exists(fixtures))
            {
                return Path.Combine(fixtures, relativePath);
            }
        }

        throw new DirectoryNotFoundException($"No test/fixtures folder above {AppContext.BaseDirectory}.");
    }

    public static IEnumerable<string> LinesOf(string relativePath) =>
        File.ReadLines(PathOf(relativePath)).Where(line => line.Length > 0);
}
