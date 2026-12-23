using System.Globalization;
using System.Text.RegularExpressions;

namespace Switchboard.Domain.Factory;

/// <summary>An issue's status on the factory board (FB11 to FB15), in the order the board groups them (FB4).</summary>
public enum IssueStatus { Ready, InProgress, NeedsDecision, Blocked, NotReady }

/// <summary>An open issue as GitHub returns it.</summary>
public sealed record GitHubIssue(int Number, string Title, IReadOnlyList<string> Labels, string Body, string Url);

/// <summary>An open pull request and the issues it closes.</summary>
public sealed record GitHubPullRequest(int Number, bool IsDraft, IReadOnlyList<int> Closes, string Url);

/// <summary>An issue's status and its reason in words.</summary>
public sealed record IssueAssessment(IssueStatus Status, string Reason);

public sealed record BoardCounts(int Ready, int InProgress, int NeedsDecision, int Blocked, int NotReady);

/// <summary>The epic an issue belongs to; its title when the epic is among the open issues.</summary>
public sealed record BoardParent(int Number, string? Title);

public sealed record BoardItem(int Number, string Title, string? Priority, IssueStatus Status, string Reason, string Url, BoardParent? Parent);

public sealed record BoardView(string Repository, IReadOnlyList<BoardItem> Items, BoardCounts Counts, bool Truncated);

/// <summary>An issue's status, worked out from the issue alone (FB11 to FB17): the one source the board uses.</summary>
public static partial class IssueStatuses
{
    private const string Ready = "Ready for an agent";

    public static IssueAssessment Of(GitHubIssue issue, string repository, IReadOnlySet<int> openIssues, IReadOnlyList<GitHubPullRequest> openPullRequests, bool truncated)
    {
        // FB11
        var pr = openPullRequests.Where(candidate => candidate.Closes.Contains(issue.Number)).OrderBy(candidate => candidate.Number).FirstOrDefault();
        if (pr is not null)
        {
            return new(IssueStatus.InProgress, pr.IsDraft ? $"PR #{pr.Number} is a draft" : $"PR #{pr.Number} is open");
        }

        // FB12
        if (issue.Labels.Contains("type:decision", StringComparer.OrdinalIgnoreCase))
        {
            return new(IssueStatus.NeedsDecision, "A decision for you");
        }

        // FB13, FB17
        // Issues and pull requests share one number sequence: whatever form names it, a number is open when
        // either list holds it, and named as a PR when it is one.
        var (numbers, elsewhere) = Dependencies(Section(issue.Body, "dependencies"), repository);
        numbers.Remove(issue.Number);
        var openPulls = openPullRequests.Select(pull => pull.Number).ToHashSet();
        var open = numbers.Where(openIssues.Contains).Order().Select(number => $"#{number}")
            .Concat(numbers.Where(number => !openIssues.Contains(number) && openPulls.Contains(number)).Order().Select(number => $"PR #{number}")).ToList();
        if (open.Count > 0)
        {
            return new(IssueStatus.Blocked, "Blocked by " + string.Join(", ", open));
        }

        if (elsewhere)
        {
            return new(IssueStatus.Blocked, "Depends on another repository; check it on GitHub");
        }

        var unknown = truncated ? numbers.Where(number => !openIssues.Contains(number) && !openPulls.Contains(number)).Order().ToList() : [];
        if (unknown.Count > 0)
        {
            return new(IssueStatus.Blocked,
                $"Depends on {string.Join(", ", unknown.Select(number => $"#{number}"))}, which is not in the first 200 open issues or pull requests; check it on GitHub");
        }

        // FB14
        var criteria = Section(issue.Body, "acceptance criteria");
        if (criteria is null || !ChecklistItem().IsMatch(criteria))
        {
            return new(IssueStatus.NotReady, "No acceptance criteria");
        }

        return new(IssueStatus.Ready, Ready); // FB15
    }

    /// <summary>The text under the first heading (levels 2 to 4) named <paramref name="name"/>, up to the next heading.</summary>
    internal static string? Section(string body, string name)
    {
        var lines = body.Replace("\r", "", StringComparison.Ordinal).Split('\n');
        var heading = Headings(lines);
        for (var at = 0; at < lines.Length; at++)
        {
            if (heading[at] is not { } title || !string.Equals(title, name, StringComparison.OrdinalIgnoreCase)) continue;

            var end = at + 1;
            while (end < lines.Length && heading[end] is null) end++; // a section ends at the next heading of any level
            return string.Join('\n', lines[(at + 1)..end]);
        }

        return null;
    }

    /// <summary>
    /// For each line, its <c>##</c>-<c>####</c> heading title, an empty title for any other heading level, or null. A line inside a fenced code block
    /// (three backticks or <c>~~~</c>, closed by the same marker) is never a heading (FB16), wherever it is.
    /// </summary>
    private static string?[] Headings(string[] lines)
    {
        var titles = new string?[lines.Length];
        string? fence = null;
        for (var at = 0; at < lines.Length; at++)
        {
            var trimmed = lines[at].TrimStart();
            if (fence is null && (trimmed.StartsWith("```", StringComparison.Ordinal) || trimmed.StartsWith("~~~", StringComparison.Ordinal))) fence = trimmed[..3];
            else if (fence is not null && trimmed.StartsWith(fence, StringComparison.Ordinal)) fence = null;
            else if (fence is null)
            {
                var match = Heading().Match(lines[at]);
                titles[at] = match.Success ? match.Groups[1].Value.Trim() : AnyHeading().IsMatch(lines[at]) ? "" : null;
            }
        }

        return titles;
    }

    /// <summary>
    /// The numbers of the issues and pull requests a Dependencies section names: full URLs, <c>owner/name#N</c>, <c>PR #N</c> and
    /// <c>#N</c>. One in another repository sets <c>Elsewhere</c>. Each form is removed once read, so no text counts twice.
    /// </summary>
    private static (HashSet<int> Numbers, bool Elsewhere) Dependencies(string? section, string repository)
    {
        var numbers = new HashSet<int>();
        var elsewhere = false;
        if (section is null) return (numbers, elsewhere);

        bool Ours(string name) => string.Equals(name, repository, StringComparison.OrdinalIgnoreCase);
        var rest = IssueUrl().Replace(section, url =>
        {
            if (!Ours(url.Groups[1].Value)) elsewhere = true;
            else numbers.Add(Number(url.Groups[3].Value));
            return " ";
        });
        rest = ShortReference().Replace(rest, reference =>
        {
            if (!Ours(reference.Groups[1].Value)) elsewhere = true;
            else numbers.Add(Number(reference.Groups[2].Value));
            return " ";
        });
        rest = PullReference().Replace(rest, reference =>
        {
            numbers.Add(Number(reference.Groups[1].Value));
            return " ";
        });
        foreach (Match reference in Reference().Matches(rest))
        {
            numbers.Add(Number(reference.Groups[1].Value));
        }

        return (numbers, elsewhere);
    }

    private static int Number(string digits) => int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0;

    [GeneratedRegex(@"^#{2,4}\s+(.+?)\s*#*\s*$")]
    private static partial Regex Heading();

    [GeneratedRegex(@"^#{1,6}\s")]
    private static partial Regex AnyHeading();

    [GeneratedRegex(@"^\s*[-*]\s+\[[ xX]\]\s", RegexOptions.Multiline)]
    private static partial Regex ChecklistItem();

    [GeneratedRegex(@"https://github\.com/([A-Za-z0-9-]+/[A-Za-z0-9_.-]+)/(issues|pull)/(\d{1,9})", RegexOptions.IgnoreCase)]
    private static partial Regex IssueUrl();

    [GeneratedRegex(@"(?<![\w/.-])([A-Za-z0-9][A-Za-z0-9-]*/[A-Za-z0-9_.-]+)#(\d{1,9})\b")]
    private static partial Regex ShortReference();

    [GeneratedRegex(@"\b(?:PR|pull request)\s*#(\d{1,9})\b", RegexOptions.IgnoreCase)]
    private static partial Regex PullReference();

    [GeneratedRegex(@"(?<![\w/])#(\d{1,9})\b")]
    private static partial Regex Reference();
}

/// <summary>What the board shows, in its order (FB3 to FB6, FB17, FB23).</summary>
public static partial class FactoryBoard
{
    /// <summary>Text from GitHub with secrets hidden (FB23).</summary>
    public static string Masked(string text) => Sessions.SecretMask.Hide(text)!;

    public static BoardView Build(string repository, IReadOnlyList<GitHubIssue> issues, IReadOnlyList<GitHubPullRequest> pullRequests, bool truncated)
    {
        var open = issues.Select(issue => issue.Number).ToHashSet();
        var titles = issues.GroupBy(issue => issue.Number).ToDictionary(group => group.Key, group => Masked(group.First().Title));
        var items = issues
            .Where(issue => !issue.Labels.Contains("epic", StringComparer.OrdinalIgnoreCase))
            .Select(issue =>
            {
                var assessment = IssueStatuses.Of(issue, repository, open, pullRequests, truncated);
                var parent = Parent().Match(issue.Body) is { Success: true } match && int.TryParse(match.Groups[1].Value, CultureInfo.InvariantCulture, out var number)
                    ? new BoardParent(number, titles.GetValueOrDefault(number))
                    : null;
                return new BoardItem(issue.Number, Masked(issue.Title), Priority(issue), assessment.Status, assessment.Reason,
                    $"https://github.com/{repository}/issues/{issue.Number}", parent);
            })
            .OrderBy(item => item.Status)
            .ThenBy(item => item.Priority ?? "P9", StringComparer.Ordinal)
            .ThenBy(item => item.Number)
            .ToList();
        int Count(IssueStatus status) => items.Count(item => item.Status == status);
        var counts = new BoardCounts(Count(IssueStatus.Ready), Count(IssueStatus.InProgress), Count(IssueStatus.NeedsDecision), Count(IssueStatus.Blocked), Count(IssueStatus.NotReady));
        return new BoardView(repository, items, counts, truncated);
    }

    private static string? Priority(GitHubIssue issue)
    {
        var label = issue.Labels.FirstOrDefault(label => PriorityName().IsMatch(label));
        if (label is not null) return label.ToUpperInvariant();
        var body = BodyPriority().Match(issue.Body);
        return body.Success ? body.Groups[1].Value.ToUpperInvariant() : null;
    }

    [GeneratedRegex(@"^[Pp][0-2]$")]
    private static partial Regex PriorityName();

    [GeneratedRegex(@"Priority:\s*\*\*([Pp][0-2])\*\*")]
    private static partial Regex BodyPriority();

    [GeneratedRegex(@"^Parent issue:.*?#(\d{1,9})", RegexOptions.Multiline)]
    private static partial Regex Parent();
}

/// <summary>A GitHub repository named <c>owner/name</c>, never an option or a path (FB19).</summary>
public static partial class RepositoryName
{
    public static bool IsValid(string? value) =>
        value is not null && Pattern().IsMatch(value) && value.Split('/')[1] is not ("." or "..");

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9-]{0,38}/[A-Za-z0-9_.][A-Za-z0-9_.-]{0,99}\z")]
    private static partial Regex Pattern();
}

/// <summary>The GitHub repository a Git config's <c>origin</c> remote points at (FB26).</summary>
public static partial class GitHubRemote
{
    public static string? RepositoryOf(string config)
    {
        var inOrigin = false;
        foreach (var raw in config.Replace("\r", "", StringComparison.Ordinal).Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith('['))
            {
                inOrigin = OriginSection().IsMatch(line);
                continue;
            }

            if (!inOrigin) continue;
            var setting = Url().Match(line);
            if (setting.Success) return Repository(setting.Groups[1].Value.Trim());
        }

        return null;
    }

    private static string? Repository(string url)
    {
        var match = GitHubUrl().Match(url);
        if (!match.Success) return null;
        var name = match.Groups[1].Value.TrimEnd('/');
        if (name.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        return RepositoryName.IsValid(name) ? name : null;
    }

    [GeneratedRegex(@"^\[remote\s+""origin""\]$")]
    private static partial Regex OriginSection();

    [GeneratedRegex(@"^url\s*=\s*(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex Url();

    [GeneratedRegex(@"^(?:https://github\.com/|git@github\.com:|ssh://git@github\.com/)([^/\s]+/[^/\s]+/?)$", RegexOptions.IgnoreCase)]
    private static partial Regex GitHubUrl();
}

/// <summary>One plan or agent session that uses a repository.</summary>
public sealed record RepositoryUse(string Repository, bool Agent, string? Plan);

public sealed record KnownRepository(string Repository, string Uses);

/// <summary>The repositories Switchboard knows, once each, agents first (FB2).</summary>
public static class KnownRepositories
{
    public static IReadOnlyList<KnownRepository> List(IEnumerable<RepositoryUse> uses) =>
        uses.GroupBy(use => use.Repository, StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var agents = group.Count(use => use.Agent);
                var plans = group.Select(use => use.Plan).OfType<string>().Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
                var parts = new List<string>();
                if (agents > 0) parts.Add(agents == 1 ? "1 agent" : $"{agents} agents");
                if (plans.Count > 0) parts.Add((plans.Count == 1 ? "plan " : "plans ") + string.Join(", ", plans));
                var name = group.FirstOrDefault(use => use.Plan is not null)?.Repository ?? group.Last().Repository;
                return (Known: new KnownRepository(name, string.Join(" · ", parts)), Agents: agents);
            })
            .OrderBy(entry => entry.Agents == 0)
            .ThenBy(entry => entry.Known.Repository, StringComparer.OrdinalIgnoreCase)
            .Select(entry => entry.Known)
            .ToList();
}
