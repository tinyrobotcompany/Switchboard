using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using Switchboard.Api.Security;
using Switchboard.Application.Plans;
using Switchboard.Domain.Plans;
using Switchboard.Infrastructure.Plans;

namespace Switchboard.Api.Plans;

/// <summary>
/// <c>POST /api/plans/{id}/replies</c> (#171, contract "Replies", ADR-0011, ADR-0013): Simon's answers from the Plan tab,
/// all for the revision he saw. Every reply is checked before any file is written, so a send acts whole or not at all.
/// Each is written as <c>replies/&lt;target&gt;-r&lt;revision&gt;.json</c>, private to Simon, by exclusive create, so a
/// second tab or a double click gets "already answered". The planner is then told with one fixed line.
/// </summary>
public static partial class PlanReplyEndpoint
{
    public const int TextMaxLength = 4000; // plan-reply.schema.json, text.maxLength
    public const int MaxReplies = 64;
    private const int MaxBodyBytes = 256 * 1024;
    private const int ReplyFileLimit = 16 * 1024; // LIMITS.replyFile in .github/scripts/plan-contracts.mjs
    private const string Unreadable = "Switchboard could not read the request. Reload the page and try again.";
    private const string NotThere = "This plan is no longer there. Reload the page.";
    internal const string BatchOnly = "A6 is given by choosing the issues to build.";
    private const UnixFileMode FolderMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private const UnixFileMode PrivateFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private static readonly JsonSerializerOptions FileJson = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static void MapPlanReplies(this WebApplication app) => app.MapPost("/api/plans/{id}/replies", SendAsync);

    private static async Task<IResult> SendAsync(
        string id, HttpContext context, PlannerNotices notices, IOptions<LocalServerOptions> options, CancellationToken cancellationToken)
    {
        if (OperatingSystem.IsWindows())
        {
            return Error(StatusCodes.Status501NotImplemented, "Plans run on macOS and Linux only.");
        }

        if (!PlanId.IsValid(id))
        {
            return Error(StatusCodes.Status404NotFound, NotThere);
        }

        var (send, refusal) = Parse(await ReadBodyAsync(context.Request, cancellationToken));
        if (send is null)
        {
            return refusal!;
        }

        // One change to this plan at a time (R7): two sends never pass the checks together, and no archive or delete runs meanwhile.
        var gate = PlanLocks.For(id);
        await gate.WaitAsync(cancellationToken);
        string? planner;
        try
        {
            // The plan as it stands now, read in this request: the revision check never uses an older copy.
            if (new PlanFolder(options.Value.StateDirectory).Read(id) is not PlanRead.Good good)
            {
                return Error(StatusCodes.Status404NotFound, NotThere);
            }

            var problem = send.Replies
                .Select(reply => PlanReplies.Problems(new PlanReply(id, send.Revision, reply.Kind, reply.Target, reply.Text, reply.Part), good.Plan).FirstOrDefault())
                .FirstOrDefault(p => p is not null);
            if (problem is not null)
            {
                return Error(StatusCodes.Status409Conflict, problem);
            }

            // BA15: under standard 4, A6 is given only by choosing the issues to build, never by a plain approve.
            if (send.Replies.Any(reply => reply is { Kind: "approve", Target: "A6" }) && PlanReplies.ApprovesBatch(good.Plan, good.Workflow))
            {
                return Error(StatusCodes.Status409Conflict, BatchOnly);
            }

            if (send.Replies.Any(reply => reply.Target == "A3")
                && (new PlanFolder(options.Value.StateDirectory).ReadOutput(id, "adrs") is not OutputRead.Good draft
                    || draft.Revision != good.Plan.GetProperty("revision").GetInt64()))
            {
                return Error(StatusCodes.Status409Conflict, "Reload the recorded architecture decisions before replying.");
            }

            if (send.Replies.Any(reply => reply.Target == "A5")
                && good.Plan.GetProperty("waitingFor").GetProperty("step").GetString() == "S9"
                && (new PlanFolder(options.Value.StateDirectory).ReadOutput(id, "backlog") is not OutputRead.Good backlog
                    || backlog.Revision != good.Plan.GetProperty("revision").GetInt64()
                    || !good.Plan.GetProperty("waitingFor").GetProperty("outputs").EnumerateArray()
                        .Select(output => output.GetString()).SequenceEqual(["backlog"])))
            {
                return Error(StatusCodes.Status409Conflict, "Reload the recorded backlog before replying.");
            }

            var planFolder = PlanLocks.FolderIn(Path.Combine(options.Value.StateDirectory, "plans"), id);
            if (!Directory.Exists(planFolder) || new DirectoryInfo(planFolder).LinkTarget is not null)
            {
                return Error(StatusCodes.Status404NotFound, NotThere); // Never made again by the send (R7).
            }

            // AR3. Validate what the tab saw first, then use one revision for both the file and its contents.
            send = send with { Revision = PlanReplies.ReplyRevision(good.Plan) };

            if (AlreadyDecided(planFolder, send) is { } decided)
            {
                return decided;
            }

            var written = Write(Path.Combine(planFolder, "replies"), id, send);
            if (written is not null)
            {
                return written;
            }

            planner = PlanLocks.RecordedPlanner(options.Value.StateDirectory, id); // Only one Switchboard recorded (R6, CP5).
        }
        finally
        {
            gate.Release();
        }

        return await NotifyAsync(planner, send.Replies.Count, notices);
    }

    /// <summary>
    /// A decision the planner has not read yet is never sent again, whatever revision it was for (R23, APB11), and a
    /// decision already read for this revision is never given twice (APB10); comments are never held back. Null when
    /// the send may go on. Call under the plan's lock, with the send at its reply revision (AR3).
    /// </summary>
    internal static IResult? AlreadyDecided(string planFolder, Send send)
    {
        var unread = PlanView.Unread(Path.Combine(planFolder, "replies"));
        if (send.Replies.FirstOrDefault(reply => reply.Kind != "comment" && unread.Contains(reply.Target)) is { } again)
        {
            return Error(StatusCodes.Status409Conflict, $"{again.Target} is already sent: the planner has not read it yet.");
        }

        // Read but not yet recorded: the planner moves a reply to done/ only after writing the next revision, but a
        // decision for this revision is never given twice either way (APB10).
        if (send.Replies.FirstOrDefault(reply => reply.Kind != "comment"
                && File.Exists(Path.Combine(planFolder, "replies", "done", $"{reply.Target}-r{send.Revision}.json"))) is { } done)
        {
            return Error(StatusCodes.Status409Conflict, $"{done.Target} is already answered");
        }

        return null;
    }

    /// <summary>Tells the plan's recorded planner with the fixed notice line (APB12), and answers how it went.</summary>
    internal static async Task<IResult> NotifyAsync(string? planner, int count, PlannerNotices notices)
    {
        if (planner is null)
        {
            return Results.Json(new { sent = count, notice = "plannerUnknown", message = "Saved. Switchboard does not know this plan's planner: connect it from the plan's card." }, statusCode: StatusCodes.Status202Accepted); // CP7
        }

        var notice = await notices.RequestAsync(planner, CancellationToken.None);
        return notice == NoticeState.PlannerEnded
            ? Results.Json(new { sent = count, notice = "plannerEnded", message = "Saved. Its planner has ended: start it again to read them." }, statusCode: StatusCodes.Status202Accepted)
            : Results.Json(new { sent = count, notice = notice == NoticeState.Sent ? "sent" : "waiting" }, statusCode: StatusCodes.Status201Created);
    }

    /// <summary>Writes every reply, or none: on any failure the files this send made are removed, and only those.</summary>
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    internal static IResult? Write(string folder, string id, Send send)
    {
        try
        {
            if (Directory.Exists(folder) && new DirectoryInfo(folder).LinkTarget is not null || File.Exists(folder))
            {
                return Error(StatusCodes.Status409Conflict, "Switchboard could not save the answers: the plan's replies folder is not its own.");
            }

            Directory.CreateDirectory(folder, FolderMode);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return Error(StatusCodes.Status500InternalServerError, "Switchboard could not save the answers. Try again.");
        }

        // The planner reads replies in the order of at: a send's comments come a millisecond before its decision, so they
        // are read at the revision they were written for, never refused as old once the decision moves the plan on (APB9).
        var now = DateTimeOffset.UtcNow;
        string Stamp(DateTimeOffset at) => at.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture);
        var files = new List<(string Name, string Json)>();
        var targets = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var reply in send.Replies)
        {
            var stamp = Stamp(reply.Kind == "comment" ? now : now.AddMilliseconds(1));
            var json = JsonSerializer.Serialize(new JsonObject
            {
                ["schemaVersion"] = 1, ["planId"] = id, ["revision"] = send.Revision, ["at"] = stamp, ["source"] = "tab",
                ["kind"] = reply.Kind, ["target"] = reply.Target, ["text"] = reply.Text,
                ["part"] = reply.Part is { } part ? new JsonObject { ["output"] = part.Output, ["id"] = part.Id } : null,
            }, FileJson);
            if (reply.Issues is { } issues)
            {
                // BA16: approveBatch carries the issues in Simon's order, after the fields every reply has.
                var withIssues = JsonNode.Parse(json)!.AsObject();
                withIssues["issues"] = new JsonArray([.. issues.Select(issue => (JsonNode)issue)]);
                json = JsonSerializer.Serialize(withIssues, FileJson);
            }

            if (System.Text.Encoding.UTF8.GetByteCount(json) > ReplyFileLimit)
            {
                return Error(StatusCodes.Status400BadRequest, $"Keep the answer to {reply.Target} shorter.");
            }

            // A reply that acts has one fixed name for the revision, so it acts once (APB10); comments may be many.
            var name = reply.Kind == "comment" ? CommentName(stamp) : $"{reply.Target}-r{send.Revision}.json";
            files.Add((name, json));
            targets[name] = reply.Target;
        }

        var (outcome, taken) = PlanReplyFiles.Write(folder, files);
        return outcome switch
        {
            ReplyFilesOutcome.Written => null,
            ReplyFilesOutcome.AlreadyThere when taken is not null => Error(StatusCodes.Status409Conflict, $"{targets[taken]} is already answered"),
            _ => Error(StatusCodes.Status500InternalServerError, "Switchboard could not save the answers. Try again."),
        };
    }

    /// <summary><c>comment-&lt;at, digits only&gt;-&lt;8 random hex digits&gt;.json</c> (contract "Replies").</summary>
    private static string CommentName(string at) =>
        $"comment-{new string([.. at.Where(char.IsAsciiDigit)])}-{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(4))}.json";

    private static (Send? Send, IResult? Refusal) Parse(byte[]? body)
    {
        if (body is null)
        {
            return (null, Error(StatusCodes.Status400BadRequest, Unreadable));
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            var items = root.GetProperty("replies");
            if (!root.GetProperty("revision").TryGetInt64(out var revision) || revision < 0 || items.ValueKind != JsonValueKind.Array || items.GetArrayLength() == 0)
            {
                return (null, Error(StatusCodes.Status400BadRequest, Unreadable));
            }

            if (items.GetArrayLength() > MaxReplies)
            {
                return (null, Error(StatusCodes.Status400BadRequest, $"Send at most {MaxReplies} answers at a time."));
            }

            var replies = new List<Reply>();
            foreach (var item in items.EnumerateArray())
            {
                var kind = item.GetProperty("kind").GetString();
                var target = item.GetProperty("target").GetString();
                if (kind == "approveBatch")
                {
                    return (null, Error(StatusCodes.Status409Conflict, BatchOnly)); // BA15: through the A6 picker only.
                }

                if (item.TryGetProperty("issues", out _))
                {
                    return (null, Error(StatusCodes.Status400BadRequest, Unreadable)); // BA15: only an approveBatch has issues.
                }

                var text = item.GetProperty("text") is { ValueKind: JsonValueKind.String } t ? t.GetString() : null;
                if (item.GetProperty("text").ValueKind is not (JsonValueKind.String or JsonValueKind.Null) || kind is null || target is null)
                {
                    return (null, Error(StatusCodes.Status400BadRequest, Unreadable));
                }

                // Only a comment names a part: { output, id } of the contract's patterns, nothing else (APB8, APB15).
                PlanReplyPart? part = null;
                if (item.TryGetProperty("part", out var given) && given.ValueKind != JsonValueKind.Null)
                {
                    if (kind != "comment" || given.ValueKind != JsonValueKind.Object || given.EnumerateObject().Count() != 2
                        || given.GetProperty("output").GetString() is not { } output || !OutputId().IsMatch(output)
                        || given.GetProperty("id").GetString() is not { } partId || !PartId().IsMatch(partId))
                    {
                        return (null, Error(StatusCodes.Status400BadRequest, Unreadable));
                    }

                    part = new PlanReplyPart(output, partId);
                }

                var problem = Problem(kind, target, text);
                if (problem is not null)
                {
                    return (null, Error(StatusCodes.Status400BadRequest, problem));
                }

                // At most one decision a send, whichever approval it names (APB9); an answer once per question.
                if (IsDecision(kind) && replies.Any(r => IsDecision(r.Kind)))
                {
                    return (null, Error(StatusCodes.Status400BadRequest, "Send one decision at a time."));
                }

                if (kind != "comment" && replies.Any(r => r.Kind != "comment" && r.Target == target))
                {
                    return (null, Error(StatusCodes.Status400BadRequest, $"{target} is in this send twice."));
                }

                replies.Add(new Reply(kind, target, text, part));
            }

            // A send about an approval holds at most one decision and its comments, never answers (APB9).
            if (replies.Any(r => IsApproval(r.Kind)) && replies.Any(r => !IsApproval(r.Kind)))
            {
                return (null, Error(StatusCodes.Status400BadRequest, "Send the approval on its own, without answers."));
            }

            return (new Send(revision, replies), null);
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return (null, Error(StatusCodes.Status400BadRequest, Unreadable));
        }
    }

    /// <summary>What is wrong with one reply on its own, before the plan is read; null when nothing.</summary>
    private static string? Problem(string kind, string target, string? text)
    {
        var question = QuestionId().IsMatch(target);
        var approval = ApprovalId().IsMatch(target);
        var (targetFits, needsText) = kind switch
        {
            "answer" or "notApplicable" => (question, (bool?)true),
            "later" => (question, false),
            "followUpsDone" => (target == "S4", false),
            "moreFollowUps" => (target == "S4", true),
            "approve" => (approval, null), // A note is optional (APB7).
            "requestChanges" or "comment" => (approval, true),
            _ => (false, false),
        };
        if (!targetFits || (needsText == false && text is not null))
        {
            return Unreadable;
        }

        if (needsText != true && text is null)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            return kind switch
            {
                "answer" => $"Type an answer to {target} first.",
                "notApplicable" => $"Say why {target} does not apply.",
                "requestChanges" => "Say what should change.",
                "comment" or "approve" => "Type a comment first.",
                _ => "Type the question you want asked.",
            };
        }

        var about = kind switch
        {
            "moreFollowUps" => "the question",
            "approve" => "the note",
            "requestChanges" or "comment" => "the comment",
            _ => $"the answer to {target}",
        };
        if (text.Length > TextMaxLength)
        {
            return $"Keep {about} to 4,000 characters.";
        }

        // Line breaks and tabs are text; any other control character is not.
        return text.Any(c => char.IsControl(c) && c is not '\n' and not '\t' and not '\r') ? $"Remove the control characters from {about}." : null;
    }

    private static async Task<byte[]?> ReadBodyAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        if (request.ContentLength > MaxBodyBytes)
        {
            return null;
        }

        var buffer = new byte[MaxBodyBytes + 1];
        var length = 0;
        int read;
        while (length < buffer.Length && (read = await request.Body.ReadAsync(buffer.AsMemory(length), cancellationToken)) > 0)
        {
            length += read;
        }

        return length > MaxBodyBytes ? null : buffer[..length];
    }

    internal static IResult Error(int status, string message) => TypedResults.Json(new { error = message }, statusCode: status);

    [GeneratedRegex("^[QF]-[0-9]{2}$")]
    private static partial Regex QuestionId();

    [GeneratedRegex("^A[0-9]{1,2}$")]
    private static partial Regex ApprovalId();

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,63}$")]
    private static partial Regex OutputId(); // plan-state.schema.json, $defs/name

    [GeneratedRegex("^[A-Za-z0-9_.-]{1,64}$")]
    private static partial Regex PartId(); // plan-state.schema.json, an output part's id

    private static bool IsDecision(string kind) => kind is "approve" or "requestChanges";

    private static bool IsApproval(string kind) => kind is "approve" or "requestChanges" or "comment";

    internal sealed record Reply(string Kind, string Target, string? Text, PlanReplyPart? Part, IReadOnlyList<long>? Issues = null);

    internal sealed record Send(long Revision, IReadOnlyList<Reply> Replies);
}
