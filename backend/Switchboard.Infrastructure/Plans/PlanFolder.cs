using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Switchboard.Domain.Plans;
using Switchboard.Domain.Sessions;

namespace Switchboard.Infrastructure.Plans;

/// <summary>What reading a plan's folder gave.</summary>
public abstract record PlanRead
{
    /// <summary>A sound plan, with its secrets hidden, and its workflow, or null when its copy could not be read.</summary>
    public sealed record Good(JsonElement Plan, PlanWorkflow? Workflow) : PlanRead;

    /// <summary>plan.json is there but was refused whole. The reason names a rule, never the content.</summary>
    public sealed record Refused(string Reason) : PlanRead;

    /// <summary>No plan.json there, or not a plan id.</summary>
    public sealed record Missing : PlanRead;
}

/// <summary>What reading one of a plan's outputs gave (APB1 to APB4).</summary>
public abstract record OutputRead
{
    /// <summary>A sound stack review, with its secrets hidden but its fixed values as written, and the output that holds it.</summary>
    public sealed record Good(JsonElement Output, JsonElement Review, long Revision) : OutputRead;

    /// <summary>The plan is not there or was refused (a missing review breaks the plan's own rules).</summary>
    public sealed record PlanNotThere : OutputRead;

    /// <summary>The plan holds no output with that id.</summary>
    public sealed record NotThere : OutputRead;

    /// <summary>The output is not a stack review.</summary>
    public sealed record OtherKind : OutputRead;

    /// <summary>The file is a link, a folder, too large or not valid JSON. The reason is for the log, never shown.</summary>
    public sealed record Unreadable(string Reason) : OutputRead;

    /// <summary>The schema or the rules refuse the review: the first problem, shown as it is.</summary>
    public sealed record Refused(string Problem) : OutputRead;

    /// <summary>The plan moved to another revision while its review was read (APB20).</summary>
    public sealed record Changed : OutputRead;
}

/// <summary>
/// Reads plans from <c>&lt;state&gt;/plans/</c> as untrusted files (PSEC-05, ADR-0011): only
/// <c>plans/&lt;id&gt;/plan.json</c> with a valid <see cref="PlanId"/>, never through a symbolic link, within its size
/// limit, valid JSON, matching plan-state.schema.json and the plan rules (<see cref="PlanRules"/>). Every string shown
/// has its secrets hidden (PSEC-04). The workflow comes from <c>plans/_workflows/&lt;name&gt;-&lt;version&gt;.json</c>
/// (ADR-0014). Nothing is ever written, run or fetched.
/// </summary>
public sealed class PlanFolder(string stateDirectory)
{
    public const long PlanFileLimit = 1024 * 1024;
    public const long WorkflowFileLimit = 256 * 1024;

    public const long OutputFileLimit = 1024 * 1024; // LIMITS.outputFile in .github/scripts/plan-contracts.mjs

    private static readonly JsonSchemaLite PlanSchema = LoadSchema("plan-state.schema.json");
    private static readonly JsonSchemaLite StackReviewSchema = LoadSchema("stack-review.schema.json");

    /// <summary>The values stack-review.schema.json fixes to a pattern or a list: shown as written, never masked (APB4).</summary>
    private static readonly HashSet<string> StackReviewFixed =
    [
        "/planId", "/standard/readAt", "/standard/sha256", "/layers/*/id", "/layers/*/proposal", "/layers/*/basedOn/*",
        "/facts/*/layer", "/facts/*/checkedAt", "/standardChanges/*/layer",
    ];
    private static readonly JsonDocumentOptions Strict = new() { MaxDepth = 64 };

    private string Plans { get; } = Path.Combine(stateDirectory, "plans");

    /// <summary>The ids of the plan folders: real folders (not links) named as plan ids, ordered.</summary>
    public IReadOnlyList<string> PlanIds()
    {
        if (!HasPlansFolder())
        {
            return [];
        }

        return [.. new DirectoryInfo(Plans).EnumerateDirectories()
            .Where(folder => PlanId.IsValid(folder.Name) && folder.LinkTarget is null)
            .Select(folder => folder.Name)
            .Order(StringComparer.Ordinal)];
    }

    /// <summary>A short description of everything a plan's reading depends on, so a watcher knows when to read again.</summary>
    public string Stamp(string id)
    {
        if (!PlanId.IsValid(id) || !HasPlansFolder())
        {
            return "";
        }

        var folder = new DirectoryInfo(Path.Combine(Plans, id));
        var workflows = new DirectoryInfo(Path.Combine(Plans, "_workflows"));
        return string.Join('|', Entries(folder).Concat(WorkflowEntries(workflows)));

        // A _workflows folder that cannot be listed leaves every plan readable without its workflow (Read uses no copy
        // from a folder it cannot list):
        // it gets a stamp of its own, which changes back when the folder can be listed again.
        static IEnumerable<string> WorkflowEntries(DirectoryInfo directory)
        {
            try
            {
                return Entries(directory).ToList();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return ["_workflows:unlistable"];
            }
        }

        // The mode is stamped too, so a file made readable by chmod alone is read again.
        // Only real folders are listed, as Read follows no link: a link is stamped by its own entry in the folder above.
        static IEnumerable<string> Entries(DirectoryInfo directory) => KindOf(directory.FullName) == EntryKind.Folder
            ? directory.EnumerateFileSystemInfos()
                .OrderBy(entry => entry.Name, StringComparer.Ordinal)
                .Select(Describe)
                .OfType<string>()
            : [];

        // An entry renamed away between the listing and its details (the planner's temporary file, renamed over
        // plan.json) is skipped: the next poll sees the folder as it is then.
        static string? Describe(FileSystemInfo entry)
        {
            try
            {
                return $"{entry.Name}:{(entry as FileInfo)?.Length}:{entry.LastWriteTimeUtc.Ticks}:{(int)entry.UnixFileMode}";
            }
            catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
            {
                return null;
            }
        }
    }

    public PlanRead Read(string id)
    {
        try
        {
            if (!PlanId.IsValid(id) || !HasPlansFolder())
            {
                return new PlanRead.Missing();
            }
        }
        catch (UnauthorizedAccessException)
        {
            return new PlanRead.Refused("could not be read");
        }

        var folder = Path.Combine(Plans, id);
        var file = Path.Combine(folder, "plan.json");
        var entry = new FileInfo(file);
        EntryKind folderKind, fileKind;
        try
        {
            folderKind = KindOf(folder);
            // A folder it may not list hides whether plan.json is there: refused, never taken for a plan that is gone.
            if (folderKind == EntryKind.Folder && !IsListable(folder))
            {
                return new PlanRead.Refused("could not be read");
            }

            fileKind = folderKind == EntryKind.Folder ? KindOf(file) : EntryKind.Absent;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new PlanRead.Refused("could not be read");
        }

        if (folderKind is EntryKind.Absent or EntryKind.File || (folderKind == EntryKind.Folder && fileKind == EntryKind.Absent))
        {
            return new PlanRead.Missing();
        }

        if (folderKind != EntryKind.Folder || fileKind != EntryKind.File)
        {
            return new PlanRead.Refused("not a plain file");
        }

        JsonDocument? document;
        string? refusal;
        try
        {
            document = ReadJson(entry, PlanFileLimit, out refusal);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new PlanRead.Refused("could not be opened");
        }

        using var _ = document;
        if (document is null)
        {
            return new PlanRead.Refused(refusal!);
        }

        try
        {
            return Checked(id, folder, document.RootElement);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Whatever a hostile file makes the checks throw, the plan is refused and the reader's caller goes on.
            return new PlanRead.Refused("could not be checked");
        }
    }

    /// <summary>
    /// Reads a plan's stack review (APB1 to APB4): the plan as it stands now, the output it names, and that output's own
    /// file in the plan's folder, never a name from the request. Opened once and read only through that handle, refused
    /// when the path is a link or not a plain file, and read no further than its limit plus one byte. Then checked by
    /// its schema and, only if the schema accepts it, by the stack review rules. Nothing is written.
    /// </summary>
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public OutputRead ReadOutput(string id, string outputId, Action? afterFileRead = null)
    {
        if (Read(id) is not PlanRead.Good good)
        {
            return new OutputRead.PlanNotThere();
        }

        var output = good.Plan.GetProperty("outputs").EnumerateArray().FirstOrDefault(o => o.GetProperty("id").GetString() == outputId);
        if (output.ValueKind == JsonValueKind.Undefined)
        {
            return new OutputRead.NotThere();
        }

        var prd = outputId == "prd" && output.GetProperty("step").GetString() == "S6"
            && output.GetProperty("kind").GetString() == "document"
            && output.GetProperty("file").GetString()!.EndsWith(".md", StringComparison.Ordinal);
        var backlog = outputId == "backlog" && output.GetProperty("step").GetString() == "S9"
            && output.GetProperty("kind").GetString() == "backlog"
            && output.GetProperty("file").GetString()!.EndsWith(".md", StringComparison.Ordinal);
        var adrs = outputId == "adrs" && output.GetProperty("step").GetString() == "S7"
            && output.GetProperty("kind").GetString() == "files"
            && output.GetProperty("file").GetString()!.EndsWith(".json", StringComparison.Ordinal);
        if (!prd && !adrs && !backlog && (outputId == "backlog" || output.GetProperty("kind").GetString() != "stackReview"))
        {
            return new OutputRead.OtherKind();
        }

        // Opened natively, never through a link and never waiting on a pipe; read only through that handle (APB2, APB19).
        var opened = NoFollowFile.Read(Path.Combine(Plans, id, output.GetProperty("file").GetString()!), OutputFileLimit);
        switch (opened.Outcome)
        {
            case NoFollowFile.Outcome.Missing:
                return new OutputRead.PlanNotThere(); // Gone since the plan was read: the plan breaks its own rules now.
            case NoFollowFile.Outcome.NotPlain:
                return new OutputRead.Unreadable("not a plain file");
            case NoFollowFile.Outcome.TooLarge:
                return new OutputRead.Unreadable("too large");
            case NoFollowFile.Outcome.Failed:
                return new OutputRead.Unreadable("could not be read");
        }

        // The revision the review was read at: the plan's before the file and again after it, or none (APB20). The
        // planner changes the review only after reading a decision on it, and a decided revision takes no second decision
        // (APB10), so no decision acts on a review changed under the same revision.
        afterFileRead?.Invoke();
        // The schema says integer, which 31.0 or 1e20 still meet: such a revision is refused, never thrown out (R11).
        if (!good.Plan.GetProperty("revision").TryGetInt64(out var revision))
        {
            return new OutputRead.Unreadable("its revision is not a whole number");
        }

        if (Read(id) is not PlanRead.Good again || !again.Plan.GetProperty("revision").TryGetInt64(out var after) || after != revision)
        {
            return new OutputRead.Changed();
        }

        var bytes = opened.Bytes!;
        try
        {
            if (prd || backlog)
            {
                return ReadDocument(good.Plan, output, bytes, revision);
            }

            using var document = JsonDocument.Parse(bytes, Strict);
            ValidateStrings(document.RootElement);
            var review = document.RootElement;
            if (adrs)
            {
                return ReadDecisions(good.Plan, output, bytes, review, revision);
            }

            if (StackReviewSchema.Problems(review).FirstOrDefault() is { } shape)
            {
                return new OutputRead.Refused(SecretMask.Hide(shape) ?? ""); // A message can quote a name from the file (APB4).
            }

            if (StackReviewRules.Problems(review, good.Plan, output).FirstOrDefault() is { } rule)
            {
                return new OutputRead.Refused(SecretMask.Hide(rule) ?? "");
            }

            return new OutputRead.Good(output.Clone(), PlanText.Masked(review, StackReviewFixed), revision);
        }
        catch (Exception exception) when (exception is JsonException)
        {
            return new OutputRead.Unreadable("not valid JSON");
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Whatever a hostile file makes the checks throw, the review is refused, as plan reads are (Read).
            return new OutputRead.Unreadable("could not be checked");
        }
    }

    private static OutputRead ReadDecisions(JsonElement plan, JsonElement output, byte[] bytes, JsonElement review, long revision)
    {
        static string? Field(JsonElement item, string key) =>
            item.ValueKind == JsonValueKind.Object && item.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString() : null;

        var recorded = plan.GetProperty("history").EnumerateArray()
            .Where(item => item.GetProperty("kind").GetString() == "outputRecorded" && item.GetProperty("target").GetString() == "S7")
            .Select(item => item.GetProperty("text").GetString())
            .LastOrDefault(text => text?.StartsWith("adrs sha256 ", StringComparison.Ordinal) == true);
        if (recorded != "adrs sha256 " + Convert.ToHexStringLower(SHA256.HashData(bytes)))
        {
            return new OutputRead.Refused("Restore the recorded architecture decisions before reviewing.");
        }

        var repository = plan.GetProperty("repository");
        var link = output.GetProperty("pullRequest").GetString();
        var name = repository.GetProperty("name").GetString();
        var parts = output.GetProperty("parts");
        var index = Field(review, "index");
        if ((link is null) != repository.GetProperty("isNew").GetBoolean()
            || (link != null && !System.Text.RegularExpressions.Regex.IsMatch(link, @"^https://github[.]com/[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+/pull/[1-9][0-9]*\z", System.Text.RegularExpressions.RegexOptions.NonBacktracking))
            || (link != null && name != null && !link.StartsWith($"https://github.com/{name}/pull/", StringComparison.OrdinalIgnoreCase))
            || string.IsNullOrWhiteSpace(index) || !review.TryGetProperty("decisions", out var decisions)
            || decisions.ValueKind != JsonValueKind.Array || decisions.GetArrayLength() != parts.GetArrayLength())
        {
            return new OutputRead.Refused("The decision index or pull request is invalid.");
        }

        var position = 0;
        foreach (var decision in decisions.EnumerateArray())
        {
            var part = parts[position++];
            var file = Field(decision, "file");
            if (file is null || !System.Text.RegularExpressions.Regex.IsMatch(file, @"^[0-9]{4}-[a-z0-9]+(-[a-z0-9]+)*[.]md\z", System.Text.RegularExpressions.RegexOptions.NonBacktracking)
                || part.GetProperty("id").GetString() != "ADR-" + file[..4]
                || part.GetProperty("label").GetString() != Field(decision, "title")
                || !index.Contains($"({file})", StringComparison.Ordinal)
                || string.IsNullOrWhiteSpace(Field(decision, "markdown")))
            {
                return new OutputRead.Refused("A decision does not match the recorded index.");
            }
        }

        return new OutputRead.Good(PlanText.Masked(output), PlanText.Masked(review), revision);
    }

    // PRD2. Compare the original bytes with the latest recording before decoding and masking.
    private static OutputRead ReadDocument(JsonElement plan, JsonElement output, byte[] bytes, long revision)
    {
        var step = output.GetProperty("step").GetString();
        var prefix = output.GetProperty("id").GetString() + " sha256 ";
        var subject = step == "S9" ? "backlog" : "PRD";
        var recorded = plan.GetProperty("history").EnumerateArray()
            .Where(item => item.GetProperty("kind").GetString() == "outputRecorded" && item.GetProperty("target").GetString() == step)
            .Select(item => item.GetProperty("text").GetString())
            .LastOrDefault(text => text?.StartsWith(prefix, StringComparison.Ordinal) == true);
        if (recorded != prefix + Convert.ToHexStringLower(SHA256.HashData(bytes)))
        {
            return new OutputRead.Refused($"The {subject} does not match the recorded draft. Ask the planner to restore it.");
        }

        var markdown = new UTF8Encoding(false, true).GetString(bytes);
        if (string.IsNullOrWhiteSpace(markdown) || markdown.Contains('\0'))
        {
            return new OutputRead.Refused($"The {subject} must be a readable Markdown document.");
        }

        return new OutputRead.Good(output.Clone(), JsonSerializer.SerializeToElement(SecretMask.Hide(markdown)), revision);
    }

    private PlanRead Checked(string id, string folder, JsonElement plan)
    {
        if (PlanSchema.Problems(plan).Count > 0)
        {
            return new PlanRead.Refused("refused by its schema");
        }

        if (!PlanWorkflow.TryVersion(plan.GetProperty("workflow"), out _))
        {
            return new PlanRead.Refused("breaks the plan rules"); // Its rules could not be checked against a workflow.
        }

        if (PlanText.HasSecretIdentifier(plan))
        {
            return new PlanRead.Refused("an identifier looks like a secret");
        }

        var workflow = ReadWorkflow(plan.GetProperty("workflow"));
        var files = Directory.EnumerateFileSystemEntries(folder).Select(Path.GetFileName).OfType<string>().ToList();
        return PlanRules.Problems(id, plan, workflow, files).Count > 0
            ? new PlanRead.Refused("breaks the plan rules")
            : new PlanRead.Good(PlanText.Masked(plan), workflow);
    }

    /// <summary>The workflow the plan names, or null when its copy is missing, a link, too large or not sound.</summary>
    private PlanWorkflow? ReadWorkflow(JsonElement named)
    {
        var name = named.GetProperty("name").GetString()!;
        if (!PlanWorkflow.TryVersion(named, out var version))
        {
            return null;
        }

        var folder = Path.Combine(Plans, "_workflows");
        var entry = new FileInfo(Path.Combine(folder, $"{name}-{version}.json"));
        if (!IsRealFolder(folder) || !IsListable(folder) || !entry.Exists || !IsPlainFile(entry))
        {
            return null;
        }

        try
        {
            using var document = ReadJson(entry, WorkflowFileLimit, out _);
            return document is null ? null : WorkflowCopy.Read(document.RootElement, name, version);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// The file's JSON, or null with the reason it was refused. An empty entry is never opened: a named pipe or a device
    /// also shows as empty, and opening one could wait for ever. At most <paramref name="limit"/> bytes are read.
    /// </summary>
    private static JsonDocument? ReadJson(FileInfo file, long limit, out string? refusal)
    {
        refusal = null;
        if (file.Length == 0)
        {
            refusal = "not valid JSON";
            return null;
        }

        if (file.Length > limit)
        {
            refusal = "too large";
            return null;
        }

        var bytes = new MemoryStream();
        using (var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            var buffer = new byte[81920];
            int read;
            while (bytes.Length <= limit && (read = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                bytes.Write(buffer, 0, read);
            }
        }

        if (bytes.Length > limit)
        {
            refusal = "too large";
            return null;
        }

        JsonDocument? document = null;
        try
        {
            document = JsonDocument.Parse(bytes.GetBuffer().AsMemory(0, (int)bytes.Length), Strict);
            ValidateStrings(document.RootElement);
            return document;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or ArgumentException)
        {
            document?.Dispose();
            refusal = "not valid JSON";
            return null;
        }
    }

    /// <summary>Throws on a string that is not valid text (an escaped lone surrogate), as reading it later would.</summary>
    private static void ValidateStrings(JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                _ = value.GetString();
                break;
            case JsonValueKind.Array:
                foreach (var item in value.EnumerateArray())
                {
                    ValidateStrings(item);
                }

                break;
            case JsonValueKind.Object:
                foreach (var property in value.EnumerateObject())
                {
                    _ = property.Name; // A name can hold a lone surrogate too.
                    ValidateStrings(property.Value);
                }

                break;
            case JsonValueKind.Number when !value.TryGetDouble(out var number) || !double.IsFinite(number):
                throw new JsonException("a number out of range");
        }
    }

    /// <summary>
    /// Whether a folder can be listed. A copy is used only from a listable _workflows, as the stamp sees only what it can
    /// list: a folder that can be searched but not listed would let a copy change unseen.
    /// </summary>
    private static bool IsListable(string path)
    {
        try
        {
            using var entries = Directory.EnumerateFileSystemEntries(path).GetEnumerator();
            _ = entries.MoveNext();
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Whether the plans folder is there as a real folder. Only a plans folder that is really not there (or is a link or
    /// a file) answers false; one that cannot be checked, such as in a state folder Switchboard may not search, throws,
    /// so no caller takes every plan for gone.
    /// </summary>
    private bool HasPlansFolder() => KindOf(Plans) == EntryKind.Folder;

    private enum EntryKind { Absent, Folder, File, Link }

    /// <summary>
    /// What is at a path, without following a link. The one way the reader asks whether something is there: only an
    /// entry that is really not there answers <see cref="EntryKind.Absent"/>; one that cannot be checked (a folder above
    /// it Switchboard may not search) throws, unlike <see cref="FileSystemInfo.Exists"/>, which answers false.
    /// </summary>
    private static EntryKind KindOf(string path)
    {
        FileAttributes attributes;
        try
        {
            attributes = File.GetAttributes(path);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return EntryKind.Absent;
        }

        return attributes.HasFlag(FileAttributes.ReparsePoint) ? EntryKind.Link
            : attributes.HasFlag(FileAttributes.Directory) ? EntryKind.Folder
            : EntryKind.File;
    }

    private static bool IsRealFolder(string path)
    {
        var folder = new DirectoryInfo(path);
        return folder.Exists && folder.LinkTarget is null;
    }

    private static bool IsPlainFile(FileInfo file) => file.Exists && file.LinkTarget is null;

    private static JsonSchemaLite LoadSchema(string name)
    {
        using var stream = typeof(PlanFolder).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"The {name} resource is missing.");
        using var document = JsonDocument.Parse(stream);
        return new JsonSchemaLite(document.RootElement);
    }

    /// <summary>Reads the parts of a workflow copy Switchboard uses, refusing the copy when any is not as expected.</summary>
    private static class WorkflowCopy
    {
        public static PlanWorkflow? Read(JsonElement root, string name, int version)
        {
            try
            {
                if (Text(root, "name", 32) != name || !PlanWorkflow.TryVersion(root, out var copied) || copied != version)
                {
                    return null;
                }

                var steps = List(root, "steps", 40, step => new WorkflowStep(
                    Id(step, "id", 'S'), Text(step, "name", 200), step.GetProperty("approval").ValueKind == JsonValueKind.Null ? null : Id(step, "approval", 'A')));
                var approvals = List(root, "approvals", 40, approval => new WorkflowApproval(
                    Id(approval, "id", 'A'), Id(approval, "step", 'S'), Text(approval, "what", 200)));
                var questions = List(root, "questions", 200, question => QuestionId(question.GetProperty("id").GetString()!));
                return new PlanWorkflow(name, version, steps, approvals, questions);
            }
            // Whatever is wrong with a copy (a missing field, a null, a wrong type), the plan is read without its workflow.
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                return null;
            }
        }

        private static List<T> List<T>(JsonElement root, string name, int limit, Func<JsonElement, T> read)
        {
            var list = root.GetProperty(name);
            if (list.GetArrayLength() > limit)
            {
                throw new FormatException($"{name} is too long");
            }

            return [.. list.EnumerateArray().Select(read)];
        }

        /// <summary>A step (<c>S1</c>…) or approval (<c>A1</c>…) id: the letter, then one or two digits.</summary>
        private static string Id(JsonElement element, string name, char letter)
        {
            var id = element.GetProperty(name).GetString()!;
            return id.Length is 2 or 3 && id[0] == letter && id[1..].All(char.IsAsciiDigit) ? id : throw new FormatException($"{name} is not an id");
        }

        private static string QuestionId(string id) =>
            id.Length == 4 && id[0] == 'Q' && id[1] == '-' && id[2..].All(char.IsAsciiDigit) ? id : throw new FormatException("not a question id");

        private static string Text(JsonElement element, string name, int limit)
        {
            var text = element.GetProperty(name).GetString()!;
            return text.Length is > 0 && text.Length <= limit ? SecretMask.Hide(text)! : throw new FormatException($"{name} is empty or too long");
        }
    }
}
