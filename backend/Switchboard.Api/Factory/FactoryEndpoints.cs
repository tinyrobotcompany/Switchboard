using System.Text.Json;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Switchboard.Api.Security;
using Switchboard.Application.Plans;
using Switchboard.Application.Sessions;
using Switchboard.Application.Terminals;
using Switchboard.Domain.Factory;
using Switchboard.Infrastructure.Factory;
using Switchboard.Infrastructure.Git;

namespace Switchboard.Api.Factory;

/// <summary>
/// The factory board (docs/rules/FB-factory-board.md): the repositories Switchboard knows, read from Git's files
/// (FB2, FB26), and one repository's open issues as work, read through <c>gh</c> from a checked POST only (FB18).
/// </summary>
public static partial class FactoryEndpoints
{
    private const string BadName = "Name the repository as owner/name.";
    private const int Limit = 200;

    public static void AddFactory(this IServiceCollection services)
    {
        services.AddOptions<GhOptions>().BindConfiguration(GhOptions.Section);
        services.AddSingleton(provider => new GhCli(
            provider.GetRequiredService<IOptions<GhOptions>>().Value,
            provider.GetRequiredService<IOptions<LocalServerOptions>>().Value.StateDirectory));
        services.AddSingleton(new GitHubRepositoryOf(new GitLocator()));
        services.AddOptions<BatchStarterOptions>().BindConfiguration(BatchStarterOptions.Section);
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<RunStartLock>(); // FR6, BS7: single starts, board reads and batch starts share it.
        services.AddSingleton<BatchStarter>();
        services.AddSingleton<BoardTitles>(); // BA20: the titles of the last board read of each repository.
        services.AddHostedService<BatchStarterService>(); // BS6: approved batches go on after a restart.
    }

    public static void MapFactory(this WebApplication app)
    {
        app.MapGet("/api/factory/repositories", ListRepositories);
        app.MapPost("/api/factory/board", ReadBoardAsync);
        app.MapPost("/api/factory/runs", StartRunAsync);
        app.MapBatchApproval(); // BA15, BA20: A6 in the Plan tab, factory code because it reads the board.
    }

    /// <summary>The folders Switchboard knows (FB2): each plan's folder, with its id, and each agent session's folder.</summary>
    private static IEnumerable<(string Folder, string? Plan)> KnownFolders(PlanCatalog plans, SessionCatalog sessions)
    {
        foreach (var entry in plans.All())
        {
            if (entry.Plan.ValueKind == JsonValueKind.Object
                && entry.Plan.TryGetProperty("repository", out var repository) && repository.ValueKind == JsonValueKind.Object
                && repository.TryGetProperty("path", out var path) && path.ValueKind == JsonValueKind.String)
            {
                yield return (path.GetString()!, entry.Id);
            }
        }

        foreach (var session in sessions.Snapshot())
        {
            if ((session.WorktreePath ?? session.ProjectDirectory) is { } folder)
            {
                yield return (folder, null);
            }
        }
    }

    /// <summary>
    /// FR4: the main checkout of a folder Switchboard knows for <paramref name="repository"/>, compared without letter
    /// case; the first in ordinal order, or null for none.
    /// </summary>
    internal static string? RunFolder(string repository, PlanCatalog plans, SessionCatalog sessions, GitHubRepositoryOf repositories) =>
        KnownFolders(plans, sessions)
            .Where(known => string.Equals(repositories.Find(known.Folder), repository, StringComparison.OrdinalIgnoreCase))
            .Select(known => repositories.MainCheckout(known.Folder))
            .OfType<string>()
            .Order(StringComparer.Ordinal)
            .FirstOrDefault();

    private static IResult ListRepositories(PlanCatalog plans, SessionCatalog sessions, GitHubRepositoryOf repositories)
    {
        var uses = new List<RepositoryUse>();
        foreach (var (folder, plan) in KnownFolders(plans, sessions))
        {
            if (repositories.Find(folder) is { } name)
            {
                uses.Add(new RepositoryUse(name, Agent: plan is null, Plan: plan));
            }
        }

        return Results.Json(new { repositories = KnownRepositories.List(uses).Select(known => new { repository = known.Repository, uses = known.Uses }) }, SessionContract.JsonOptions);
    }

    private static async Task<IResult> ReadBoardAsync(
        HttpRequest request, GhCli gh, IOptions<GhOptions> options, ITerminalHost terminals, PlanCatalog plans, SessionCatalog sessions,
        GitHubRepositoryOf repositories, IOptions<LocalServerOptions> local, RunStartLock starting, BoardTitles titles, CancellationToken cancellationToken)
    {
        var repository = await RepositoryAsync(request, cancellationToken);
        if (!RepositoryName.IsValid(repository))
        {
            return Results.Json(new { message = BadName }, statusCode: StatusCodes.Status400BadRequest);
        }

        var (board, refusal) = await BoardAsync(repository!, gh, options.Value, cancellationToken);
        if (board is null)
        {
            return refusal!;
        }

        titles.Remember(board);
        var runs = await GoingRunsAsync(repository!, terminals, local.Value.StateDirectory, starting, cancellationToken); // FR11
        // BA5: the issues an unfinished batch of this repository holds, so the A6 picker never offers them again.
        var inBatch = BatchStarter.Records(local.Value.StateDirectory)
            .Where(batch => batch.Record is not null && string.Equals((string)batch.Record["repository"]!, repository, StringComparison.OrdinalIgnoreCase))
            .SelectMany(batch => BatchStarter.Held(local.Value.StateDirectory, batch))
            .Distinct()
            .Order();
        return Results.Json(new
        {
            repository = board.Repository,
            readAt = DateTimeOffset.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
            truncated = board.Truncated,
            runs,
            canStart = RunFolder(repository!, plans, sessions, repositories) is not null,
            inBatch,
            counts = new { ready = board.Counts.Ready, inProgress = board.Counts.InProgress, needsDecision = board.Counts.NeedsDecision, blocked = board.Counts.Blocked, notReady = board.Counts.NotReady },
            items = board.Items.Select(item => new
            {
                number = item.Number,
                title = item.Title,
                priority = item.Priority,
                status = JsonNamingPolicy.CamelCase.ConvertName(item.Status.ToString()),
                reason = item.Reason,
                url = item.Url,
                parent = item.Parent is null ? null : new { number = item.Parent.Number, title = item.Parent.Title },
            }),
        }, SessionContract.JsonOptions);
    }

    /// <summary>The board of <paramref name="repository"/>, read with the two FB20 commands; or the FB21 or FB22 refusal.</summary>
    private static async Task<(BoardView? Board, IResult? Refusal)> BoardAsync(string repository, GhCli gh, GhOptions options, CancellationToken cancellationToken)
    {
        var (board, problem) = await BoardViewAsync(repository, gh, options, cancellationToken);
        return board is null ? (null, Unavailable(problem!)) : (board, null);
    }

    /// <summary>The board of <paramref name="repository"/>, read with the two FB20 commands; or the FB21 or FB22 sentence.</summary>
    internal static async Task<(BoardView? Board, string? Problem)> BoardViewAsync(string repository, GhCli gh, GhOptions options, CancellationToken cancellationToken)
    {
        if (!options.Enabled)
        {
            return (null, "Reading GitHub is turned off in Switchboard's settings.");
        }

        var read = await gh.ReadBoardAsync(repository, cancellationToken);
        if (read.Failure is { } failure)
        {
            return (null, Message(failure, repository));
        }

        if (Issues(read.IssuesJson) is not { } issues || PullRequests(read.PullRequestsJson, repository) is not { } pullRequests)
        {
            return (null, Message(GhFailure.Unreadable, repository));
        }

        var truncated = issues.Count >= Limit || pullRequests.Count >= Limit; // FB17: either list may be cut short
        return (FactoryBoard.Build(repository, issues, pullRequests, truncated), null);
    }

    private static IResult Unavailable(string message) => Results.Json(new { message }, statusCode: StatusCodes.Status503ServiceUnavailable);

    private static string Message(GhFailure failure, string repository) => failure switch
    {
        GhFailure.NotInstalled => "Switchboard needs the GitHub CLI (gh). Install it, then try again.",
        GhFailure.NotLoggedIn => "Log in to GitHub first: run gh auth login in a terminal, then try again.",
        GhFailure.RepositoryNotFound => $"GitHub found no repository {repository} that you can read.",
        GhFailure.TimedOut => "GitHub did not answer in time. Try again.",
        _ => "GitHub's answer could not be read. Try again.",
    };

    private static async Task<string?> RepositoryAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        try
        {
            using var body = await JsonDocument.ParseAsync(request.Body, cancellationToken: cancellationToken);
            return body.RootElement.ValueKind == JsonValueKind.Object
                && body.RootElement.TryGetProperty("repo", out var repo) && repo.ValueKind == JsonValueKind.String
                ? repo.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>gh's issue list, checked field by field; null when it is not the expected shape (FB21).</summary>
    private static List<GitHubIssue>? Issues(string? json) => Parse(json, item =>
        Int(item, "number") is { } number && Text(item, "title") is { } title && Text(item, "body") is { } body && Text(item, "url") is { } url
        && item.TryGetProperty("labels", out var labels) && labels.ValueKind == JsonValueKind.Array
        && labels.EnumerateArray().All(label => label.ValueKind == JsonValueKind.Object && Text(label, "name") is not null)
            ? new GitHubIssue(number, title, [.. labels.EnumerateArray().Select(label => Text(label, "name")!)], body, url)
            : null);

    /// <summary>gh's pull request list; a PR closes only the issues of this repository it names (FB11).</summary>
    private static List<GitHubPullRequest>? PullRequests(string? json, string repository) => Parse(json, item =>
        Int(item, "number") is { } number && Text(item, "url") is { } url
        && item.TryGetProperty("isDraft", out var draft) && draft.ValueKind is JsonValueKind.True or JsonValueKind.False
        && item.TryGetProperty("closingIssuesReferences", out var closes) && closes.ValueKind == JsonValueKind.Array
        && closes.EnumerateArray().All(close => close.ValueKind == JsonValueKind.Object && Int(close, "number") is not null)
            ? new GitHubPullRequest(number, draft.GetBoolean(),
                [.. closes.EnumerateArray().Where(close => string.Equals(RepositoryOf(close), repository, StringComparison.OrdinalIgnoreCase)).Select(close => Int(close, "number")!.Value)], url)
            : null);

    /// <summary>A closing reference's <c>owner/name</c>, or null when gh did not say.</summary>
    private static string? RepositoryOf(JsonElement close) =>
        close.TryGetProperty("repository", out var repository) && repository.ValueKind == JsonValueKind.Object
        && Text(repository, "name") is { } name
        && repository.TryGetProperty("owner", out var owner) && owner.ValueKind == JsonValueKind.Object && Text(owner, "login") is { } login
            ? $"{login}/{name}"
            : null;

    private static List<T>? Parse<T>(string? json, Func<JsonElement, T?> item) where T : class
    {
        if (json is null) return null;
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array) return null;
            var list = new List<T>();
            foreach (var element in document.RootElement.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.Object || item(element) is not { } parsed) return null;
                list.Add(parsed);
            }

            return list;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static int? Int(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) && number > 0 ? number : null;

    private static string? Text(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
