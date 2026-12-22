using Switchboard.Domain.Factory;

namespace Switchboard.Domain.Tests.Factory;

/// <summary>FB19, FB26, FB23, FB2: repository names, Git remotes, secret masking and the list of known repositories.</summary>
public sealed class RepositoryNameTests
{
    [Theory]
    [InlineData("tinyrobotcompany/Switchboard", true)]
    [InlineData("o/n", true)]
    [InlineData("a-b/c.d_e-f", true)]
    [InlineData("o/.github", true)]
    [InlineData("", false)]
    [InlineData("o", false)]
    [InlineData("o/n/x", false)]
    [InlineData("-o/n", false)]
    [InlineData("o/-n", false)]
    [InlineData("--repo=evil/x", false)]
    [InlineData("o/.", false)]
    [InlineData("o/..", false)]
    [InlineData("o /n", false)]
    [InlineData("o/n\n", false)]
    [InlineData("o/n;rm", false)]
    [InlineData("_o/n", false)]
    [InlineData("o/n$(id)", false)]
    public void A_repository_is_owner_slash_name_and_never_an_option(string value, bool valid) // FB19
    {
        Assert.Equal(valid, RepositoryName.IsValid(value));
    }

    [Fact]
    public void Names_are_limited_in_length() // FB19
    {
        Assert.True(RepositoryName.IsValid(new string('a', 39) + "/" + new string('b', 100)));
        Assert.False(RepositoryName.IsValid(new string('a', 40) + "/n"));
        Assert.False(RepositoryName.IsValid("o/" + new string('b', 101)));
        Assert.False(RepositoryName.IsValid(null));
    }

    [Theory]
    [InlineData("https://github.com/tinyrobotcompany/Switchboard.git", "tinyrobotcompany/Switchboard")]
    [InlineData("https://github.com/tinyrobotcompany/Switchboard", "tinyrobotcompany/Switchboard")]
    [InlineData("https://github.com/tinyrobotcompany/Switchboard/", "tinyrobotcompany/Switchboard")]
    [InlineData("git@github.com:simonholmes001/voxa.git", "simonholmes001/voxa")]
    [InlineData("ssh://git@github.com/o/n.git", "o/n")]
    [InlineData("https://GitHub.com/o/n", "o/n")]
    [InlineData("https://gitlab.com/o/n.git", null)]
    [InlineData("https://github.com.evil.example/o/n", null)]
    [InlineData("https://github.com/o", null)]
    [InlineData("https://github.com/-o/n", null)]
    [InlineData("/Users/simon/bare.git", null)]
    public void The_origin_url_names_a_github_repository_or_nothing(string url, string? repository) // FB26
    {
        Assert.Equal(repository, GitHubRemote.RepositoryOf($"[core]\n\tbare = false\n[remote \"origin\"]\n\turl = {url}\n\tfetch = +refs/heads/*:refs/remotes/origin/*\n"));
    }

    [Theory]
    [InlineData("[remote \"upstream\"]\n\turl = https://github.com/o/n\n")]
    [InlineData("[core]\n\tbare = false\n")]
    [InlineData("")]
    [InlineData("[remote \"origin\"]\n\tfetch = x\n[remote \"other\"]\n\turl = https://github.com/o/n\n")]
    public void Only_the_origin_remote_counts(string config) // FB26
    {
        Assert.Null(GitHubRemote.RepositoryOf(config));
    }

    [Fact]
    public void Owner_and_name_are_compared_without_letter_case() // FB26 FB2
    {
        var list = KnownRepositories.List([
            new RepositoryUse("Tinyrobotcompany/switchboard", Agent: true, Plan: null),
            new RepositoryUse("tinyrobotcompany/Switchboard", Agent: true, Plan: null),
            new RepositoryUse("tinyrobotcompany/Switchboard", Agent: false, Plan: "coding-factory"),
        ]);

        var only = Assert.Single(list);
        Assert.Equal("2 agents · plan coding-factory", only.Uses);
    }

    [Fact]
    public void Repositories_with_agents_come_first_then_alphabetical() // FB2
    {
        var list = KnownRepositories.List([
            new RepositoryUse("o/zeta", Agent: false, Plan: "z"),
            new RepositoryUse("o/beta", Agent: false, Plan: "b"),
            new RepositoryUse("o/yak", Agent: true, Plan: null),
            new RepositoryUse("o/alpha", Agent: true, Plan: null),
            new RepositoryUse("o/alpha", Agent: false, Plan: "a"),
            new RepositoryUse("o/beta", Agent: false, Plan: "c"),
        ]);

        Assert.Equal(["o/alpha", "o/yak", "o/beta", "o/zeta"], list.Select(known => known.Repository));
        Assert.Equal(["1 agent · plan a", "1 agent", "plans b, c", "plan z"], list.Select(known => known.Uses));
    }

    // Built from two parts, as scripts/security.sh does, so the secret scanner never sees a whole key in the source.
    private const string FakeAwsKey = "AK" + "IAQZ7M4RW2XK9PLT3V";

    [Theory]
    [InlineData("token ghp_abcdefghijklmnopqrstuvwxyz0123456789 end", "token [hidden] end")]
    [InlineData("gho_abcdefghijklmnopqrstuvwxyz0123456789", "[hidden]")]
    [InlineData("github_pat_11ABCDEFG0123456789_abcdefghijklmnopqrstuvwxyz", "[hidden]")]
    [InlineData("key sk-proj-ABCDEFGHIJKLMNOPQRSTUV1234", "key [hidden]")]
    [InlineData(FakeAwsKey, "[hidden]")]
    [InlineData("Ask about sk- prefixes", "Ask about sk- prefixes")]
    [InlineData("A normal title", "A normal title")]
    [InlineData("Login fails with password=Hunter2abc9", "Login fails with password=[hidden]")]
    public void Secret_looking_text_is_hidden_by_the_one_mask_every_page_uses(string text, string shown) // FB23
    {
        Assert.Equal(shown, FactoryBoard.Masked(text));
        Assert.Equal(Switchboard.Domain.Sessions.SecretMask.Hide(text), FactoryBoard.Masked(text));
    }
}
