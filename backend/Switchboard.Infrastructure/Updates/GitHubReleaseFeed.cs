using System.Net.Http.Headers;
using System.Text.Json;
using Switchboard.Application.Updates;

namespace Switchboard.Infrastructure.Updates;

/// <summary>
/// Reads Switchboard's latest published release from GitHub's public releases API: the one outbound call ADR-0004
/// rule 8 allows. The request carries only an identifying User-Agent (GitHub requires one): no token, no cookie, no
/// session data.
/// </summary>
public sealed class GitHubReleaseFeed(HttpClient http, ReleaseVersion installed) : IReleaseFeed
{
    public static readonly Uri LatestRelease = new("https://api.github.com/repos/tinyrobotcompany/Switchboard/releases/latest");

    /// <summary>A release answer is a few kilobytes; a larger one is not read.</summary>
    private const int MaxAnswerBytes = 1_000_000;

    public async Task<ReleaseVersion?> LatestAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await ReadLatestAsync(cancellationToken);
        }
        catch (Exception unavailable) when (!cancellationToken.IsCancellationRequested
            && unavailable is HttpRequestException or TaskCanceledException or IOException)
        {
            return null; // Offline, unreachable or timed out. Only the caller's own cancellation is thrown.
        }
    }

    private async Task<ReleaseVersion?> ReadLatestAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, LatestRelease);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("Switchboard", installed.ToString()));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > MaxAnswerBytes)
        {
            return null;
        }

        var body = await ReadLimitedAsync(response.Content, cancellationToken);
        return body is null ? null : TagOf(body);
    }

    private static async Task<byte[]?> ReadLimitedAsync(HttpContent content, CancellationToken cancellationToken)
    {
        await using var stream = await content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > MaxAnswerBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    private static ReleaseVersion? TagOf(byte[] body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("tag_name", out var tag)
                && tag.ValueKind == JsonValueKind.String
                && ReleaseVersion.TryParse(tag.GetString(), out var version)
                ? version
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
