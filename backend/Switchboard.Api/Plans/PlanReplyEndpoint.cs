using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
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
                .Select(reply => PlanReplies.Problems(new PlanReply(id, send.Revision, reply.Kind, reply.Target, reply.Text), good.Plan).FirstOrDefault())
                .FirstOrDefault(p => p is not null);
            if (problem is not null)
            {
                return Error(StatusCodes.Status409Conflict, problem);
            }

            var planFolder = PlanLocks.FolderIn(Path.Combine(options.Value.StateDirectory, "plans"), id);
            if (!Directory.Exists(planFolder) || new DirectoryInfo(planFolder).LinkTarget is not null)
            {
                return Error(StatusCodes.Status404NotFound, NotThere); // Never made again by the send (R7).
            }

            // A reply the planner has not read yet is never sent again, whatever revision it was for (R23).
            var unread = PlanView.Unread(Path.Combine(planFolder, "replies"));
            if (send.Replies.FirstOrDefault(reply => unread.Contains(reply.Target)) is { } again)
            {
                return Error(StatusCodes.Status409Conflict, $"{again.Target} is already sent: the planner has not read it yet.");
            }

            var written = Write(Path.Combine(planFolder, "replies"), id, send);
            if (written is not null)
            {
                return written;
            }

            planner = PlanLocks.RecordedPlanner(options.Value.StateDirectory, id, planFolder); // Only one Switchboard recorded (R6, CP5).
        }
        finally
        {
            gate.Release();
        }

        if (planner is null)
        {
            return Results.Json(new { sent = send.Replies.Count, notice = "plannerUnknown", message = "Saved. Switchboard does not know this plan's planner: connect it from the plan's card." }, statusCode: StatusCodes.Status202Accepted); // CP7
        }

        var notice = await notices.RequestAsync(planner, CancellationToken.None);
        return notice == NoticeState.PlannerEnded
            ? Results.Json(new { sent = send.Replies.Count, notice = "plannerEnded", message = "Saved. Its planner has ended: start it again to read them." }, statusCode: StatusCodes.Status202Accepted)
            : Results.Json(new { sent = send.Replies.Count, notice = notice == NoticeState.Sent ? "sent" : "waiting" }, statusCode: StatusCodes.Status201Created);
    }

    /// <summary>Writes every reply, or none: on any failure the files this send made are removed, and only those.</summary>
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private static IResult? Write(string folder, string id, Send send)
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

        var at = DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture);
        var made = new List<string>();
        IResult? failure = null;
        foreach (var reply in send.Replies)
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(new JsonObject
            {
                ["schemaVersion"] = 1, ["planId"] = id, ["revision"] = send.Revision, ["at"] = at, ["source"] = "tab",
                ["kind"] = reply.Kind, ["target"] = reply.Target, ["text"] = reply.Text, ["part"] = null,
            }, FileJson);
            if (bytes.Length > ReplyFileLimit)
            {
                failure = Error(StatusCodes.Status400BadRequest, $"Keep the answer to {reply.Target} shorter.");
                break;
            }

            var final = Path.Combine(folder, $"{reply.Target}-r{send.Revision}.json");
            var temporary = Path.Combine(folder, $".{Guid.NewGuid():N}.tmp");
            try
            {
                using (var stream = new FileStream(temporary, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = PrivateFile }))
                {
                    stream.Write(bytes);
                    stream.Flush(flushToDisk: true);
                }

                // Never replaces a file: one already there was sent before, from this or another tab.
                File.Move(temporary, final, overwrite: false);
                made.Add(final);
            }
            catch (IOException) when (File.Exists(final))
            {
                failure = Error(StatusCodes.Status409Conflict, $"{reply.Target} is already answered");
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                failure = Error(StatusCodes.Status500InternalServerError, "Switchboard could not save the answers. Try again.");
            }
            finally
            {
                Remove(temporary);
            }

            if (failure is not null)
            {
                break;
            }
        }

        if (failure is not null)
        {
            made.ForEach(Remove);
        }

        return failure;
    }

    private static void Remove(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Best effort: the first failure is the one reported.
        }
    }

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
                var text = item.GetProperty("text") is { ValueKind: JsonValueKind.String } t ? t.GetString() : null;
                if (item.GetProperty("text").ValueKind is not (JsonValueKind.String or JsonValueKind.Null) || kind is null || target is null)
                {
                    return (null, Error(StatusCodes.Status400BadRequest, Unreadable));
                }

                if (kind is "approve" or "requestChanges" or "comment")
                {
                    return (null, Error(StatusCodes.Status400BadRequest, "Approve it in the planner's terminal.")); // ADR-0005
                }

                var problem = Problem(kind, target, text);
                if (problem is not null)
                {
                    return (null, Error(StatusCodes.Status400BadRequest, problem));
                }

                if (replies.Any(r => r.Target == target))
                {
                    return (null, Error(StatusCodes.Status400BadRequest, $"{target} is in this send twice."));
                }

                replies.Add(new Reply(kind, target, text));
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
        var (targetFits, needsText) = kind switch
        {
            "answer" or "notApplicable" => (question, true),
            "later" => (question, false),
            "followUpsDone" => (target == "S4", false),
            "moreFollowUps" => (target == "S4", true),
            _ => (false, false),
        };
        if (!targetFits || (!needsText && text is not null))
        {
            return Unreadable;
        }

        if (!needsText)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            return kind switch
            {
                "answer" => $"Type an answer to {target} first.",
                "notApplicable" => $"Say why {target} does not apply.",
                _ => "Type the question you want asked.",
            };
        }

        var about = kind == "moreFollowUps" ? "the question" : $"the answer to {target}";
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

    private static IResult Error(int status, string message) => TypedResults.Json(new { error = message }, statusCode: status);

    [GeneratedRegex("^[QF]-[0-9]{2}$")]
    private static partial Regex QuestionId();

    private sealed record Reply(string Kind, string Target, string? Text);

    private sealed record Send(long Revision, IReadOnlyList<Reply> Replies);
}
