using Switchboard.Domain.Sessions;
using Switchboard.Infrastructure.Claude;

namespace Switchboard.Infrastructure.Tests.Claude;

/// <summary>
/// Point 1 of Simon's review (2026-12-06): a Claude Code session belongs to the Git repository of the folder it works
/// in (its <c>cwd</c>, recorded on every line), with a worktree counted under its main repository.
/// </summary>
public sealed class ClaudeLocationTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("switchboard-claude-git-").FullName;

    public void Dispose() => Directory.Delete(root, recursive: true);

    private string Repository(string name)
    {
        var path = Path.Combine(root, name);
        Directory.CreateDirectory(Path.Combine(path, ".git"));
        File.WriteAllText(Path.Combine(path, ".git", "HEAD"), "ref: refs/heads/main\n");
        return path;
    }

    private static string Line(string cwd, string branch = "main") =>
        $$$"""{"type":"user","timestamp":"2026-12-06T08:00:00Z","cwd":{{{System.Text.Json.JsonSerializer.Serialize(cwd)}}},"gitBranch":"{{{branch}}}","message":{"role":"user","content":"hello"}}""";

    [Fact]
    public void A_session_in_a_subfolder_belongs_to_its_repository()
    {
        var template = Repository("project-template");
        var subfolder = Directory.CreateDirectory(Path.Combine(template, "template", "base")).FullName;

        var events = new ClaudeTranscriptReader("s").Read(Line(subfolder));

        Assert.Equal(new SessionStarted(AgentKind.ClaudeCode, template, "main", template, subfolder), events[0].Payload); // Launched in the subfolder.
    }

    [Fact]
    public void The_branch_comes_from_the_repository_and_follows_a_switch_in_the_same_folder()
    {
        var voxa = Repository("Voxa");
        var reader = new ClaudeTranscriptReader("s");
        Assert.Equal(new SessionStarted(AgentKind.ClaudeCode, voxa, "main", voxa), reader.Read(Line(voxa, "stale"))[0].Payload);

        File.WriteAllText(Path.Combine(voxa, ".git", "HEAD"), "ref: refs/heads/fix/retry\n");

        Assert.Equal(new LocationChanged(voxa, "fix/retry", voxa), reader.Read(Line(voxa, "stale"))[0].Payload);
        Assert.IsType<MessageAdded>(Assert.Single(reader.Read(Line(voxa, "stale"))).Payload); // Nothing changed again.
    }

    [Fact]
    public void A_detached_head_shows_no_branch_even_when_the_line_records_one()
    {
        var voxa = Repository("Voxa");
        var reader = new ClaudeTranscriptReader("s");
        reader.Read(Line(voxa, "main"));
        File.WriteAllText(Path.Combine(voxa, ".git", "HEAD"), "3f1f1e0f9a013f1f1e0f9a013f1f1e0f9a013f1f\n");

        Assert.Equal(new LocationChanged(voxa, null, voxa), reader.Read(Line(voxa, "main"))[0].Payload);
    }

    [Fact]
    public void Another_folder_in_the_same_repository_changes_nothing()
    {
        var template = Repository("project-template");
        var reader = new ClaudeTranscriptReader("s");
        reader.Read(Line(Directory.CreateDirectory(Path.Combine(template, "template", "base")).FullName));

        var events = reader.Read(Line(Directory.CreateDirectory(Path.Combine(template, "src")).FullName));

        Assert.IsType<MessageAdded>(Assert.Single(events).Payload);
    }

    [Fact]
    public void Moving_to_another_repository_moves_the_session_there()
    {
        const string applications = "/usr/bin"; // Outside any repository, unlike the test run's temporary folder.
        var voxa = Repository("Voxa");
        var reader = new ClaudeTranscriptReader("s");

        var first = reader.Read(Line(applications))[0].Payload;
        var second = reader.Read(Line(voxa, "fix/retry"))[0].Payload;

        Assert.Equal(new SessionStarted(AgentKind.ClaudeCode, applications, "main"), first); // Not a repository: as is.
        Assert.Equal(new LocationChanged(voxa, "main", voxa), second); // The branch Git has checked out wins over the line's.
    }

    [Fact]
    public void A_session_in_a_repository_keeps_its_name_when_it_works_in_another()
    {
        // Simon, 2026-12-09: the name is always the session's own repository.
        var plugins = Repository("plugins");
        var skills = Repository("skills");
        var reader = new ClaudeTranscriptReader("s");
        reader.Read(Line(plugins));

        Assert.IsType<MessageAdded>(Assert.Single(reader.Read(Line(skills))).Payload);
        Assert.IsType<MessageAdded>(Assert.Single(reader.Read(Line("/usr/bin"))).Payload); // Nor outside any repository.
    }
}
