using System.Net;
using System.Text;
using Switchboard.Application.Updates;
using Switchboard.Infrastructure.Updates;

namespace Switchboard.Infrastructure.Tests.Updates;

public sealed class GitHubReleaseFeedTests
{
    [Fact]
    public async Task It_reads_the_latest_release_tag_from_Switchboards_own_repository()
    {
        var handler = new Answer(HttpStatusCode.OK, """{"tag_name":"v0.24.0","name":"Switchboard v0.24.0","body":"notes"}""");

        var latest = await Feed(handler).LatestAsync(CancellationToken.None);

        Assert.Equal(new ReleaseVersion(0, 24, 0), latest);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("https://api.github.com/repos/tinyrobotcompany/Switchboard/releases/latest", request.RequestUri!.ToString());
        Assert.Null(request.Content); // Nothing is sent but the request itself.
        Assert.Equal("Switchboard/0.23.1", request.Headers.UserAgent.ToString()); // GitHub refuses requests without one.
        Assert.Contains("application/vnd.github+json", request.Headers.Accept.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(request.Headers, header => header.Key is "Authorization" or "Cookie");
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, """{"message":"Not Found"}""")]
    [InlineData(HttpStatusCode.Forbidden, """{"message":"API rate limit exceeded"}""")]
    [InlineData(HttpStatusCode.OK, "not json")]
    [InlineData(HttpStatusCode.OK, """{"tag_name":"v1.0.0-rc.1"}""")]
    [InlineData(HttpStatusCode.OK, """{"tag_name":42}""")]
    [InlineData(HttpStatusCode.OK, """{"name":"no tag"}""")]
    [InlineData(HttpStatusCode.OK, "[]")]
    public async Task An_answer_that_is_not_a_release_gives_nothing(HttpStatusCode status, string body)
    {
        Assert.Null(await Feed(new Answer(status, body)).LatestAsync(CancellationToken.None));
    }

    [Fact]
    public async Task An_oversized_answer_is_not_read()
    {
        var huge = $$"""{"tag_name":"v0.24.0","body":"{{new string('x', 2_000_000)}}"}""";

        Assert.Null(await Feed(new Answer(HttpStatusCode.OK, huge)).LatestAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Offline_unreachable_or_timed_out_gives_nothing()
    {
        Assert.Null(await Feed(new Failing(new HttpRequestException("offline"))).LatestAsync(CancellationToken.None));
        Assert.Null(await Feed(new Failing(new TaskCanceledException("timed out"))).LatestAsync(CancellationToken.None));
        Assert.Null(await Feed(new Failing(new IOException("connection reset"))).LatestAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_page_that_goes_away_is_not_mistaken_for_offline()
    {
        using var leaving = new CancellationTokenSource();
        await leaving.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Feed(new Failing(new TaskCanceledException())).LatestAsync(leaving.Token));
    }

    private static GitHubReleaseFeed Feed(HttpMessageHandler handler) => new(new HttpClient(handler), new ReleaseVersion(0, 23, 1));

    private sealed class Failing(Exception failure) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromException<HttpResponseMessage>(failure);
    }

    private sealed class Answer(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }
}
