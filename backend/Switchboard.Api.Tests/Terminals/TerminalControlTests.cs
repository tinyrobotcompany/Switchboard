using System.Net;
using System.Text;
using System.Text.Json;
using Switchboard.Api.Tests.Security;
using Switchboard.Application.Terminals;
using Switchboard.Domain.Sessions;

namespace Switchboard.Api.Tests.Terminals;

/// <summary>
/// SWB-062 (#45): <c>POST /api/terminals</c> starts an agent in a project folder inside the home folder (PRD CTL-01), and
/// <c>DELETE /api/terminals/{id}</c> stops one Switchboard started (PRD CTL-03; the page asks Simon first).
/// </summary>
public sealed class TerminalControlTests : IDisposable
{
    private readonly FakeTerminalHost terminals = new();
    private readonly SwitchboardFactory factory = new();
    private readonly TerminalsApp app;

    public TerminalControlTests() => app = new TerminalsApp(factory, terminals);

    public void Dispose()
    {
        app.Dispose();
        factory.Dispose();
    }

    private string Project(string name)
    {
        var path = Path.Combine(factory.HomeDirectory, name);
        Directory.CreateDirectory(path);
        return path;
    }

    [Theory]
    [InlineData("claudeCode", AgentKind.ClaudeCode)]
    [InlineData("codex", AgentKind.Codex)]
    public async Task Starts_the_chosen_agent_in_a_project_folder_and_answers_with_its_terminal(string agent, AgentKind kind)
    {
        var project = Project("Voxa");

        using var response = await SendAsync(HttpMethod.Post, "/api/terminals", Body(agent, project));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var start = Assert.Single(terminals.Starts);
        Assert.Equal(kind, start.Agent);
        Assert.EndsWith("/home/Voxa", start.ProjectDirectory, StringComparison.Ordinal);
        Assert.Equal((120, 40), (start.Columns, start.Rows));
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(FakeTerminalHost.KnownId, body.RootElement.GetProperty("id").GetString());
        Assert.Equal(agent, body.RootElement.GetProperty("agent").GetString());
    }

    [Theory]
    [InlineData(AgentKind.ClaudeCode)]
    [InlineData(AgentKind.Codex)]
    public async Task A_session_Switchboard_shows_is_resumed_by_its_agent_in_the_folder_it_was_started_in(AgentKind kind)
    {
        var voxa = Project("Voxa");
        var backend = Project(Path.Combine("Voxa", "backend"));
        Seen(Session, new SessionStarted(kind, voxa, "main", voxa, backend));

        using var response = await SendAsync(HttpMethod.Post, "/api/terminals", JsonSerializer.Serialize(new { resume = Session }));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var start = Assert.Single(terminals.Starts);
        Assert.Equal((kind, Session), (start.Agent, start.Resume));
        Assert.EndsWith("/home/Voxa/backend", start.ProjectDirectory, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_resume_of_a_session_Switchboard_does_not_show_starts_nothing()
    {
        using var response = await SendAsync(HttpMethod.Post, "/api/terminals", JsonSerializer.Serialize(new { resume = Session }));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("Switchboard does not show that session.", await ErrorAsync(response));
        Assert.Empty(terminals.Starts);
    }

    [Fact]
    public async Task A_session_started_outside_the_home_folder_is_not_resumed()
    {
        Seen(Session, new SessionStarted(AgentKind.Codex, "/usr/bin", null));

        using var response = await SendAsync(HttpMethod.Post, "/api/terminals", JsonSerializer.Serialize(new { resume = Session }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(terminals.Starts);
    }

    [Theory]
    [InlineData("""{"resume":7}""")]
    [InlineData("""{"resume":""}""")]
    [InlineData("""{"resume":"not-a-session"}""")]
    [InlineData("""{"resume":"3f1f1e0f-9a01-4f1f-9e0f-9a013f1f1e0f; rm -rf ~"}""")]
    [InlineData("""{"resume":"3f1f1e0f-9a01-4f1f-9e0f-9a013f1f1e0f","agent":"codex","projectDirectory":"/x"}""")]
    public async Task A_resume_that_is_not_a_session_id_alone_is_refused(string body)
    {
        using var response = await SendAsync(HttpMethod.Post, "/api/terminals", body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(terminals.Starts);
    }

    [Fact]
    public async Task Once_asked_the_start_finishes_even_if_the_browser_goes_away()
    {
        using var response = await SendAsync(HttpMethod.Post, "/api/terminals", Body("codex", Project("Voxa")));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.False(Assert.Single(terminals.StartTokens).CanBeCanceled); // Bounded by the tmux timeout instead.
    }

    [Fact]
    public async Task A_folder_typed_in_another_case_is_accepted_where_the_file_system_ignores_case()
    {
        var project = Project("Voxa");
        var otherCase = project.ToUpperInvariant();
        var ignoresCase = Directory.Exists(otherCase); // macOS and Windows by default; Linux not.

        using var response = await SendAsync(HttpMethod.Post, "/api/terminals", Body("codex", otherCase));

        Assert.Equal(ignoresCase ? HttpStatusCode.Created : HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task The_home_folder_itself_may_be_chosen()
    {
        using var response = await SendAsync(HttpMethod.Post, "/api/terminals", Body("codex", factory.HomeDirectory));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Theory]
    [InlineData("outside")]
    [InlineData("sibling")]
    [InlineData("dot-dot")]
    [InlineData("link-out")]
    [InlineData("missing")]
    [InlineData("relative")]
    [InlineData("file")]
    [InlineData("nul")]
    public async Task A_folder_that_is_not_an_existing_folder_inside_the_home_folder_is_refused(string kind)
    {
        var outside = Path.Combine(factory.StateDirectory, "outside");
        Directory.CreateDirectory(outside);
        var path = kind switch
        {
            "outside" => outside,
            "sibling" => Directory.CreateDirectory(factory.HomeDirectory + "-other").FullName, // Shares the home folder's prefix.
            "dot-dot" => Path.Combine(factory.HomeDirectory, "..", "outside"),
            "link-out" => Directory.CreateSymbolicLink(Path.Combine(factory.HomeDirectory, "link"), outside).FullName,
            "missing" => Path.Combine(factory.HomeDirectory, "missing"),
            "relative" => "Voxa",
            "nul" => Path.Combine(factory.HomeDirectory, "bad\0name"),
            _ => CreateFile(Path.Combine(factory.HomeDirectory, "notes.txt")),
        };

        using var response = await SendAsync(HttpMethod.Post, "/api/terminals", Body("claudeCode", path));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(
            "Choose an existing folder inside your home folder.",
            JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("error").GetString());
        Assert.Empty(terminals.Starts);
    }

    [Fact]
    public async Task A_link_to_a_folder_inside_the_home_folder_starts_there()
    {
        var project = Project("Voxa");
        var link = Directory.CreateSymbolicLink(Path.Combine(factory.HomeDirectory, "voxa-link"), project).FullName;

        using var response = await SendAsync(HttpMethod.Post, "/api/terminals", Body("claudeCode", link));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.EndsWith("/home/Voxa", Assert.Single(terminals.Starts).ProjectDirectory, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"agent":"gemini","projectDirectory":"PROJECT"}""")]
    [InlineData("""{"projectDirectory":"PROJECT"}""")]
    [InlineData("""{"agent":"claudeCode"}""")]
    [InlineData("""{"agent":1,"projectDirectory":"PROJECT"}""")]
    [InlineData("not json")]
    [InlineData("[]")]
    public async Task A_request_without_a_known_agent_and_a_folder_is_refused(string body)
    {
        var project = Project("Voxa");

        using var response = await SendAsync(HttpMethod.Post, "/api/terminals", body.Replace("PROJECT", project, StringComparison.Ordinal));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(terminals.Starts);
    }

    [Fact]
    public async Task When_tmux_fails_the_page_is_told_why()
    {
        terminals.Failure = new TerminalHostException("tmux did not answer within 10 s.");

        using var response = await SendAsync(HttpMethod.Post, "/api/terminals", Body("claudeCode", Project("Voxa")));

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(
            "The agent could not be started: tmux did not answer within 10 s.",
            JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Starting_needs_the_session_cookie_and_Switchboards_origin()
    {
        var body = Body("claudeCode", Project("Voxa"));

        using var withoutCookie = await SendAsync(HttpMethod.Post, "/api/terminals", body, signIn: false);
        using var foreign = await SendAsync(HttpMethod.Post, "/api/terminals", body, origin: "http://evil.example");

        Assert.Equal(HttpStatusCode.Unauthorized, withoutCookie.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, foreign.StatusCode);
        Assert.Empty(terminals.Starts);
    }

    [Fact]
    public async Task Stops_a_terminal_Switchboard_started()
    {
        using var response = await SendAsync(HttpMethod.Delete, $"/api/terminals/{FakeTerminalHost.KnownId}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal([FakeTerminalHost.KnownId], terminals.Stops);
    }

    [Fact]
    public async Task Stopping_an_unknown_terminal_is_not_found()
    {
        using var response = await SendAsync(HttpMethod.Delete, "/api/terminals/11111111-1111-1111-1111-111111111111");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task When_stopping_fails_the_page_is_told_why()
    {
        terminals.Failure = new TerminalHostException("tmux did not answer within 10 s.");

        using var response = await SendAsync(HttpMethod.Delete, $"/api/terminals/{FakeTerminalHost.KnownId}");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(
            "The agent could not be stopped: tmux did not answer within 10 s.",
            JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Stopping_needs_the_session_cookie_and_Switchboards_origin()
    {
        using var withoutCookie = await SendAsync(HttpMethod.Delete, $"/api/terminals/{FakeTerminalHost.KnownId}", signIn: false);
        using var foreign = await SendAsync(HttpMethod.Delete, $"/api/terminals/{FakeTerminalHost.KnownId}", origin: "http://evil.example");

        Assert.Equal(HttpStatusCode.Unauthorized, withoutCookie.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, foreign.StatusCode);
        Assert.Empty(terminals.Stops);
    }

    private const string Session = "3f1f1e0f-9a01-4f1f-9e0f-9a013f1f1e0f";

    /// <summary>The session as the log follower would have reported it.</summary>
    private void Seen(string id, SessionStarted started) =>
        app.Sessions.Receive(new SessionEvent(id, null, DateTimeOffset.UtcNow, "{}", started));

    private static async Task<string?> ErrorAsync(HttpResponseMessage response)
    {
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("error").GetString();
    }

    private static string Body(string agent, string projectDirectory) =>
        JsonSerializer.Serialize(new { agent, projectDirectory });

    private static string CreateFile(string path)
    {
        File.WriteAllText(path, "notes");
        return path;
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method, string path, string? body = null, bool signIn = true, string? origin = null)
    {
        using var client = app.CreateLocalClient();
        var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }

        request.Headers.Add("Origin", origin ?? SwitchboardFactory.LocalOrigin);
        if (signIn)
        {
            SwitchboardFactory.WithCookie(request, await app.SignInAsync(client));
        }

        return await client.SendAsync(request);
    }
}
