using Switchboard.Infrastructure.Git;

namespace Switchboard.Infrastructure.Tests.Git;

/// <summary>
/// Point 1 of Simon's review (2026-12-06): a session belongs to the Git repository of its latest command. The
/// repositories here are made of the files Git keeps (<c>.git</c>, <c>HEAD</c>), never a real repository.
/// </summary>
public sealed class GitLocatorTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("switchboard-git-").FullName;

    public void Dispose() => Directory.Delete(root, recursive: true);

    private string Repository(string name, string head = "ref: refs/heads/main")
    {
        var path = Path.Combine(root, name);
        Directory.CreateDirectory(Path.Combine(path, ".git"));
        File.WriteAllText(Path.Combine(path, ".git", "HEAD"), head + "\n");
        return path;
    }

    private string Worktree(string repository, string path, string branch)
    {
        var gitDirectory = Path.Combine(repository, ".git", "worktrees", Path.GetFileName(path));
        Directory.CreateDirectory(gitDirectory);
        File.WriteAllText(Path.Combine(gitDirectory, "HEAD"), $"ref: refs/heads/{branch}\n");
        File.WriteAllText(Path.Combine(gitDirectory, "commondir"), "../..\n");
        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path, ".git"), $"gitdir: {gitDirectory}\n");
        return path;
    }

    [Fact]
    public void A_folder_inside_a_repository_belongs_to_that_repository_and_its_branch()
    {
        var voxa = Repository("Voxa");
        var deep = Directory.CreateDirectory(Path.Combine(voxa, "backend", "src")).FullName;

        var location = new GitLocator().Locate(deep);

        Assert.Equal(new GitLocation(voxa, voxa, "main"), location);
    }

    [Fact]
    public void A_worktree_belongs_to_its_main_repository_and_has_its_own_branch()
    {
        var voxa = Repository("Voxa");
        var worktree = Worktree(voxa, Path.Combine(root, "elsewhere", "voxa-fix"), "fix/retry");

        var location = new GitLocator().Locate(Path.Combine(worktree));

        Assert.Equal(new GitLocation(worktree, voxa, "fix/retry"), location);
    }

    [Fact]
    public void A_worktree_without_a_commondir_file_still_finds_its_main_repository()
    {
        var voxa = Repository("Voxa");
        var worktree = Worktree(voxa, Path.Combine(voxa, ".worktrees", "fix"), "fix/x");
        File.Delete(Path.Combine(voxa, ".git", "worktrees", "fix", "commondir"));

        Assert.Equal(new GitLocation(worktree, voxa, "fix/x"), new GitLocator().Locate(worktree));
    }

    [Fact]
    public void A_submodule_is_a_repository_of_its_own()
    {
        var voxa = Repository("Voxa");
        var moduleGit = Path.Combine(voxa, ".git", "modules", "lib");
        Directory.CreateDirectory(moduleGit);
        File.WriteAllText(Path.Combine(moduleGit, "HEAD"), "ref: refs/heads/develop\n");
        var lib = Directory.CreateDirectory(Path.Combine(voxa, "lib")).FullName;
        File.WriteAllText(Path.Combine(lib, ".git"), "gitdir: ../.git/modules/lib\n");

        Assert.Equal(new GitLocation(lib, lib, "develop"), new GitLocator().Locate(lib));
    }

    [Fact]
    public void A_dot_git_file_pointing_nowhere_is_not_a_repository()
    {
        var broken = Directory.CreateDirectory(Path.Combine(root, "broken")).FullName;
        File.WriteAllText(Path.Combine(broken, ".git"), $"gitdir: {Path.Combine(root, "gone", ".git", "worktrees", "x")}\n");

        Assert.Null(new GitLocator().Locate(broken));
    }

    [Fact]
    public void A_detached_head_has_no_branch()
    {
        var voxa = Repository("Voxa", head: "3f1f1e0f9a013f1f1e0f9a013f1f1e0f9a013f1f");

        Assert.Equal(new GitLocation(voxa, voxa, null), new GitLocator().Locate(voxa));
    }

    // System folders, since the test run's own temporary folder may sit inside a repository (scripts/test.sh uses .artifacts/).
    [Theory]
    [InlineData("/usr/bin")]
    [InlineData("/switchboard-test-missing/x")]
    [InlineData("")]
    [InlineData("relative/path")]
    public void A_folder_outside_any_repository_or_not_there_has_no_location(string path)
    {
        Assert.Null(new GitLocator().Locate(path));
    }

    [Fact]
    public void A_broken_dot_git_file_is_not_a_repository()
    {
        var broken = Directory.CreateDirectory(Path.Combine(root, "broken")).FullName;
        File.WriteAllText(Path.Combine(broken, ".git"), "not a gitdir line\n");

        Assert.Null(new GitLocator().Locate(broken));
    }


    [Fact]
    public void A_folder_that_becomes_a_repository_is_found_on_the_next_look()
    {
        var plain = Directory.CreateDirectory(Path.Combine(root, "plain")).FullName;
        File.WriteAllText(Path.Combine(plain, ".git"), "not a gitdir line\n");
        var locator = new GitLocator();
        Assert.Null(locator.Locate(plain));

        File.Delete(Path.Combine(plain, ".git"));
        Repository("plain"); // The agent ran git init there.

        Assert.Equal(new GitLocation(plain, plain, "main"), locator.Locate(plain));
    }
    [Fact]
    public void A_folder_is_placed_once_but_its_branch_is_read_every_time()
    {
        var voxa = Repository("Voxa");
        var locator = new GitLocator();
        Assert.Equal("main", locator.Locate(voxa)!.Branch);

        File.WriteAllText(Path.Combine(voxa, ".git", "HEAD"), "ref: refs/heads/fix/retry\n");
        Assert.Equal(new GitLocation(voxa, voxa, "fix/retry"), locator.Locate(voxa)); // The agent switched branch.

        File.Delete(Path.Combine(voxa, ".git", "HEAD"));
        Directory.Delete(Path.Combine(voxa, ".git"));
        Assert.Equal(new GitLocation(voxa, voxa, null), locator.Locate(voxa)); // Where it is was looked up once.
    }
}
