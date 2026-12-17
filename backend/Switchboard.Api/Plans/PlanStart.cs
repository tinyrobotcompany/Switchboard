using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using Switchboard.Api.Security;
using Switchboard.Api.Terminals;
using Switchboard.Application.Terminals;
using Switchboard.Domain.Plans;
using Switchboard.Domain.Sessions;

namespace Switchboard.Api.Plans;

/// <summary>
/// <c>POST /api/plans</c> (#170, PIX-01): starts a plan in an existing folder or a new repository. The idea,
/// repository, agent and terminal go to the plan folder's <c>start.json</c>, private to Simon, and the planner starts
/// with a fixed first message that names only the plan folder, so nothing Simon typed reaches a command line or a
/// terminal (Option A, agreed by Simon; the planner reads the file with <c>plan-state start --from</c>). The guard has
/// already checked Host, Origin and the session cookie (ADR-0004). Every refusal is a sentence the Plan tab shows as
/// it is, and a refused or failed start leaves no plan folder and no new repository folder behind.
/// </summary>
public static partial class PlanStart
{
    /// <summary>The longest idea plan.json accepts (plan-state.schema.json, <c>idea.maxLength</c>).</summary>
    public const int IdeaMaxLength = 4000;

    private const int MaxBodyBytes = 32 * 1024; // An idea of 4,000 characters of up to 4 bytes each, and the rest.
    private const int NameMaxLength = 200; // plan-state.schema.json, repository.name.maxLength
    private const int PathMaxLength = 1024; // plan-state.schema.json, repository.path.maxLength
    private const int FolderNameMaxBytes = 255; // NAME_MAX on macOS and Linux: one folder name, in bytes.
    private const string TooLong = "Choose a folder with a shorter path: at most 1,024 characters.";
    private const int StartColumns = 120;
    private const int StartRows = 40;
    private const string Unreadable = "Switchboard could not read the request. Reload the page and try again.";
    private const string NotAFolder = "Choose an existing folder inside your home folder.";
    private const int MaxIdTries = 1000;
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private const string NoParent = "Create the new project in an existing folder inside your home folder.";

    // One start at a time, so two starts never take the same plan id.
    private static readonly SemaphoreSlim Starting = new(1, 1);

    public static void MapPlanStart(this WebApplication app) => app.MapPost("/api/plans", StartAsync);

    private static async Task<IResult> StartAsync(
        HttpContext context, ITerminalHost terminals, IOptions<LocalServerOptions> options, CancellationToken cancellationToken)
    {
        if (OperatingSystem.IsWindows())
        {
            return Error(StatusCodes.Status501NotImplemented, "Plans run on macOS and Linux only."); // Private files need Unix modes.
        }

        var (request, refusal) = await ReadAsync(context.Request, options.Value.HomeDirectory, cancellationToken);
        if (request is null)
        {
            return refusal!;
        }

        var plans = Path.Combine(options.Value.StateDirectory, "plans");
        var staging = Path.Combine(options.Value.StateDirectory, "plans-starting");
        // A request the page gave up on while it waited its turn makes nothing (#197, B5). Once the first side effect
        // is made, the start finishes or is undone, whatever the page does.
        await Starting.WaitAsync(cancellationToken);
        string? planFolder = null;
        var madeFolder = false;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (request.IsNew && Exists(request.Folder))
            {
                return Error(StatusCodes.Status409Conflict, AlreadyExists(request.Folder));
            }

            if (StillStarting(plans, request.Folder))
            {
                return Error(StatusCodes.Status409Conflict, $"A plan for {request.Folder} is still starting. Look in Sessions for its planner before starting another.");
            }

            // The plan folder is made complete in a staging folder of Switchboard's own, then moved into place. The move
            // never replaces a folder holding anything (rename(2) may replace one made empty in the instant before), and
            // undo removes only what this start wrote, so a start never overwrites or deletes another writer's files.
            Directory.CreateDirectory(plans, OwnerOnly);
            Directory.CreateDirectory(staging, OwnerOnly);
            var staged = Path.Combine(staging, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staged, OwnerOnly);
            var terminal = Guid.NewGuid().ToString("D");
            WriteStartFile(Path.Combine(staged, "start.json"), request, terminal);
            var id = Claim(plans, request.IdBase, staged);
            planFolder = Path.Combine(plans, id);
            // Switchboard's own record of its planner, outside the plan folder (CP4, CP17).
            if (!PlanLocks.WriteRecord(Path.GetDirectoryName(plans)!, id, terminal, atStart: true))
            {
                throw new IOException("its planner record could not be written");
            }

            if (request.IsNew)
            {
                if (!NewFolder.TryCreate(request.Folder))
                {
                    return Error(StatusCodes.Status409Conflict, AlreadyExists(request.Folder)); // Arrived since the check.
                }

                madeFolder = true;
            }

            // Fixed text: the plan folder is Switchboard's own path with an id it made, never anything Simon typed.
            var message = $"Use the plan skill: Switchboard started a new plan. Its folder is {planFolder}; start it from the start.json there.";
            var started = await terminals.StartAsync(
                new TerminalStart(request.Agent, request.Folder, StartColumns, StartRows, Id: terminal, FirstMessage: message),
                CancellationToken.None);
            planFolder = null; // Started: the plan folder stays.
            return TypedResults.Json(new { id, terminal = started.Id }, SessionContract.JsonOptions, statusCode: StatusCodes.Status201Created);
        }
        catch (Exception error) when (error is TerminalHostException or InvalidOperationException or ArgumentException)
        {
            return Error(StatusCodes.Status500InternalServerError, $"The planner could not be started: {error.Message}");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return Error(StatusCodes.Status500InternalServerError, $"The plan could not be written: {error.Message}");
        }
        finally
        {
            if (planFolder is not null)
            {
                Undo(planFolder, madeFolder ? request.Folder : null);
            }

            RemoveStaged(staging);

            Starting.Release();
        }
    }

    /// <summary>The request, checked; or the refusal to answer with.</summary>
    private static async Task<(StartRequest? Request, IResult? Refusal)> ReadAsync(HttpRequest http, string home, CancellationToken cancellationToken)
    {
        var bytes = await ReadBodyAsync(http, cancellationToken);
        if (bytes is null)
        {
            return (null, Error(StatusCodes.Status400BadRequest, Unreadable));
        }

        string idea, agentName;
        string? path, name;
        bool isNew;
        try
        {
            using var document = JsonDocument.Parse(bytes);
            var root = document.RootElement;
            var repository = root.GetProperty("repository");
            idea = root.GetProperty("idea").GetString()!;
            agentName = root.GetProperty("agent").GetString()!;
            path = repository.GetProperty("path").GetString();
            name = repository.GetProperty("name").GetString();
            isNew = repository.GetProperty("isNew").GetBoolean();
            if (idea is null || agentName is null)
            {
                return (null, Error(StatusCodes.Status400BadRequest, Unreadable));
            }
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return (null, Error(StatusCodes.Status400BadRequest, Unreadable)); // Not JSON, a field missing or of another kind, or a lone surrogate.
        }

        if (string.IsNullOrWhiteSpace(idea))
        {
            return (null, Error(StatusCodes.Status400BadRequest, "Describe your idea first."));
        }

        if (idea.Length > IdeaMaxLength)
        {
            return (null, Error(StatusCodes.Status400BadRequest, "Keep the idea under 4,000 characters."));
        }

        AgentKind? agent = agentName switch { "claudeCode" => AgentKind.ClaudeCode, "codex" => AgentKind.Codex, _ => null };
        if (agent is null)
        {
            return (null, Error(StatusCodes.Status400BadRequest, "Choose Claude Code or Codex for the planner."));
        }

        // tmux refuses a folder with a control character, so it is refused here, before any folder or file is made.
        if (path is not null && path.Any(char.IsControl))
        {
            return (null, Error(StatusCodes.Status400BadRequest, "Choose a folder whose path has no line breaks or other control characters."));
        }

        if (!isNew)
        {
            var folder = path is null ? null : ProjectFolder.InsideHome(home, path);
            if (folder is not null && folder.Length > PathMaxLength)
            {
                return (null, Error(StatusCodes.Status400BadRequest, TooLong)); // Linux allows longer paths than the plan state (Codex, #195).
            }

            return folder is null
                ? (null, Error(StatusCodes.Status400BadRequest, NotAFolder))
                : (new StartRequest(idea, folder, null, false, agent.Value, Path.GetFileName(Path.TrimEndingDirectorySeparator(folder))), null);
        }

        // A new project needs no GitHub repository (Simon, #197); a name given is only recorded for later steps. Neither
        // part may be . or .. (#170 review) or start with "-", where a command would read it as an option (#197, B6).
        if (name is not null && (name.Length > NameMaxLength || !RepositoryName().IsMatch(name)
            || name.Split('/').Any(part => part is "." or ".." || part.StartsWith('-'))))
        {
            return (null, Error(StatusCodes.Status400BadRequest, "Name the GitHub repository as owner/name, for example tinyrobotcompany/plant-care, or leave it empty."));
        }

        var leaf = path is null ? "" : Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        if (leaf.StartsWith('-'))
        {
            return (null, Error(StatusCodes.Status400BadRequest, "Choose a folder name that does not start with -."));
        }
        var parent = path is null || !Path.IsPathFullyQualified(path) || leaf is "" or "." or ".."
            ? null
            : ProjectFolder.InsideHome(home, Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(path))!);
        if (parent is not null && Path.Combine(parent, leaf).Length > PathMaxLength)
        {
            return (null, Error(StatusCodes.Status400BadRequest, TooLong));
        }

        if (Encoding.UTF8.GetByteCount(leaf) > FolderNameMaxBytes)
        {
            return (null, Error(StatusCodes.Status400BadRequest, "Choose a shorter folder name: at most 255 bytes."));
        }

        return parent is null
            ? (null, Error(StatusCodes.Status400BadRequest, NoParent))
            : (new StartRequest(idea, Path.Combine(parent, leaf), name, true, agent.Value, name is null ? leaf : name[(name.IndexOf('/', StringComparison.Ordinal) + 1)..]), null);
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

    /// <summary>
    /// Moves the staged plan folder to a free id taken from the repository's name or folder (lowercase letters, digits
    /// and dashes), trying the next one while an id is taken, and answers the id.
    /// </summary>
    private static string Claim(string plans, string from, string staged)
    {
        var slug = NotIdCharacters().Replace(from.ToLowerInvariant(), "-").Trim('-');
        slug = slug.Length > 56 ? slug[..56].TrimEnd('-') : slug;
        slug = PlanId.IsValid(slug) ? slug : "plan";
        for (var next = 1; next <= MaxIdTries; next++)
        {
            var id = next == 1 ? slug : $"{slug}-{next}";
            var target = Path.Combine(plans, id);
            if (Exists(target) || Exists(Path.Combine(Path.GetDirectoryName(plans)!, "archive", "plans", id))
                || PlanLocks.HasRecord(Path.GetDirectoryName(plans)!, id))
            {
                continue; // Taken, an archived plan's, or still with a planner record: a new plan never takes its id (R20, CP4).
            }

            try
            {
                Directory.Move(staged, target); // Refused if the id was taken meanwhile.
                return id;
            }
            catch (IOException) when (Exists(target))
            {
                // Taken between the check and the move: the next id.
            }
        }

        throw new IOException($"there are already {MaxIdTries} plans named {slug}");
    }

    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private static void WriteStartFile(string file, StartRequest request, string terminal)
    {
        var body = new
        {
            schemaVersion = 1,
            idea = request.Idea,
            repository = new { path = request.Folder, name = request.Name, isNew = request.IsNew },
            agent = request.Agent == AgentKind.ClaudeCode ? "claudeCode" : "codex",
            terminal,
        };
        using var stream = new FileStream(file, new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite,
        });
        stream.Write(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(body, StartJson)));
    }

    /// <summary>
    /// Removes what a start that did not finish made, and only that: its start.json, then its plan folder and the new
    /// repository folder, each only if nothing else was written there since.
    /// </summary>
    private static void Undo(string planFolder, string? newFolder)
    {
        try
        {
            var state = Path.GetDirectoryName(Path.GetDirectoryName(planFolder)!)!;
            PlanLocks.RemoveRecord(state, Path.GetFileName(planFolder), archived: false);
            File.Delete(Path.Combine(planFolder, "start.json"));
            if (!Directory.EnumerateFileSystemEntries(planFolder).Any())
            {
                Directory.Delete(planFolder);
            }

            if (newFolder is not null && Directory.Exists(newFolder) && !Directory.EnumerateFileSystemEntries(newFolder).Any())
            {
                Directory.Delete(newFolder);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Best effort: the start already failed and says so.
        }
    }

    private static string AlreadyExists(string folder) =>
        $"{folder} already exists. Choose another name, or start the plan in the existing folder.";

    /// <summary>
    /// Whether a plan for <paramref name="folder"/> is still starting: Switchboard wrote its start.json in the last ten
    /// minutes and its planner has not yet written plan.json (option A, Simon, #170 review). A start file that cannot be
    /// read names no folder.
    /// </summary>
    private static bool StillStarting(string plans, string folder) => StartingPlans.Names(plans, folder);

    /// <summary>Removes staged plan folders a failed start left: they are Switchboard's own, never a plan yet.</summary>
    private static void RemoveStaged(string staging)
    {
        try
        {
            if (Directory.Exists(staging))
            {
                Directory.Delete(staging, recursive: true);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Best effort: a later start removes it.
        }
    }

    // A file, folder or link: anything there, even a link to nowhere.
    private static bool Exists(string path) => File.Exists(path) || Directory.Exists(path) || new FileInfo(path).LinkTarget is not null;

    private static IResult Error(int status, string message) => TypedResults.Json(new { error = message }, statusCode: status);

    // Unescaped, so the idea's accents and emoji stay as Simon typed them.
    private static readonly JsonSerializerOptions StartJson = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    [GeneratedRegex("^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$")]
    private static partial Regex RepositoryName();

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NotIdCharacters();

    private sealed record StartRequest(string Idea, string Folder, string? Name, bool IsNew, AgentKind Agent, string IdBase);
}
