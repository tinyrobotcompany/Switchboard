using Switchboard.Domain.Sessions;

namespace Switchboard.Domain.Tests.Sessions;

/// <summary>
/// Issue #108: secrets in agents' text are hidden before Switchboard shows it. The fake secrets are built from pieces
/// at run time, so the source holds nothing that looks like a secret to the repository's secret scan.
/// </summary>
public sealed class SecretMaskTests
{
    private const string Hidden = SecretMask.Hidden;

    private static string Chars(char c, int count) => new(c, count);

    private static string Mixed(int count) =>
        string.Concat(Enumerable.Range(0, count).Select(i => "aB3xK9qZ7m"[i % 10]));

    public static TheoryData<string, string> ProviderKeys => new()
    {
        { "OpenAI", "sk" + "-proj-" + Mixed(48) },
        { "OpenAI (old)", "sk" + "-" + Mixed(48) },
        { "Anthropic", "sk" + "-ant-api03-" + Mixed(60) + "-" + Mixed(6) },
        { "GitHub classic", "gh" + "p_" + Mixed(36) },
        { "GitHub app", "gh" + "s_" + Mixed(36) },
        { "GitHub fine-grained", "github" + "_pat_" + Mixed(22) + "_" + Mixed(59) },
        { "AWS access key", "AK" + "IA" + Chars('Q', 8) + "7XK2M4PZ" },
        { "Azure client secret", "a1B" + "8Q~" + Mixed(31) },
        { "JWT", "ey" + "J" + Mixed(20) + ".ey" + "J" + Mixed(30) + "." + Mixed(43) },
    };

    [Theory]
    [MemberData(nameof(ProviderKeys))]
    public void A_provider_key_is_hidden_and_the_words_around_it_kept(string _, string key)
    {
        Assert.Equal($"Using {Hidden} for the call.", SecretMask.Hide($"Using {key} for the call."));
    }

    [Fact]
    public void A_bearer_token_is_hidden_but_the_scheme_kept()
    {
        var text = "curl -H \"Authorization: Bearer " + Mixed(40) + "\" https://api.example.com";
        Assert.Equal($"curl -H \"Authorization: Bearer {Hidden}\" https://api.example.com", SecretMask.Hide(text));
    }

    [Fact]
    public void A_private_key_block_is_hidden_whole()
    {
        var block = "-----BEGIN " + "OPENSSH PRIVATE KEY-----\n" + Mixed(70) + "\n" + Mixed(70) + "\n-----END "
            + "OPENSSH PRIVATE KEY-----";
        Assert.Equal($"Key:\n{Hidden}\nDone.", SecretMask.Hide($"Key:\n{block}\nDone."));
    }

    [Fact]
    public void A_private_key_block_cut_off_before_its_end_is_hidden_to_the_end()
    {
        var text = "Key:\n-----BEGIN " + "RSA PRIVATE KEY-----\n" + Mixed(70);
        Assert.Equal($"Key:\n{Hidden}", SecretMask.Hide(text));
    }

    [Theory]
    [InlineData("PASSWORD=", "", "")]
    [InlineData("db_password: ", "", "")]
    [InlineData("client_secret = ", "\"", "\"")]
    [InlineData("\"api_key\": ", "\"", "\"")]
    [InlineData("export GITHUB_TOKEN=", "'", "'")]
    [InlineData("aws_secret_access_key = ", "", "")]
    [InlineData("AccountKey=", "", ";")]
    [InlineData("SharedAccessKey=", "", "")]
    public void An_assigned_secret_keeps_its_name_and_hides_its_value(string name, string open, string close)
    {
        var text = name + open + "hunter2-" + Mixed(12) + close;
        Assert.Equal(name + open + Hidden + close, SecretMask.Hide(text));
    }

    [Theory]
    [InlineData("Done. Reviewed the diff and all 412 tests pass.")]
    [InlineData("max_tokens: 4096")]
    [InlineData("input_tokens: 123456789")]
    [InlineData("The token: expired")]
    [InlineData("tokenizer = Tokenizer()")]
    [InlineData("password: ${{ secrets.DB_PASSWORD }}")]
    [InlineData("OPENAI_API_KEY=$OPENAI_API_KEY")]
    [InlineData("Set the secret OPENAI_API_KEY in the repository.")]
    [InlineData("git switch -c feat/mask-secrets && git push -u origin feat/mask-secrets")]
    [InlineData("/Users/example/Projects/skills/task-skeleton/SKILL.md")]
    [InlineData("credentials: read-only")]
    [InlineData("var token = await GetTokenAsync(cancellationToken);")]
    [InlineData("cancellationToken: CancellationToken.None)")]
    [InlineData("secret = Secrets.Read(name2)")]
    [InlineData("credential = DefaultAzureCredential(exclude_interactive_browser_credential=True)")]
    [InlineData("PWD: /Users/example/Projects2")]
    [InlineData("__credential=`git credential fill`")]
    [InlineData("Commit 7e6bc0f4a1d2c3b4e5f60718293a4b5c6d7e8f90 merged.")]
    public void Ordinary_text_is_left_alone(string text)
    {
        Assert.Equal(text, SecretMask.Hide(text));
    }

    [Fact]
    public void Several_secrets_in_one_text_are_all_hidden()
    {
        var text = "gh" + "p_" + Mixed(36) + " and sk" + "-" + Mixed(48);
        Assert.Equal($"{Hidden} and {Hidden}", SecretMask.Hide(text));
    }

    [Fact]
    public void Hiding_twice_changes_nothing_more()
    {
        var once = SecretMask.Hide("PASSWORD=hunter2-" + Mixed(12) + " gh" + "p_" + Mixed(36));
        Assert.Equal(once, SecretMask.Hide(once));
    }

    [Fact]
    public void No_text_stays_no_text()
    {
        Assert.Null(SecretMask.Hide(null));
        Assert.Equal("", SecretMask.Hide(""));
    }
}
