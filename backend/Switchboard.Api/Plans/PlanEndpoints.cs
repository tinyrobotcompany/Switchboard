using Microsoft.Extensions.Options;
using Switchboard.Api.Security;
using Switchboard.Application.Plans;
using Switchboard.Domain.Plans;
using Switchboard.Infrastructure.Plans;

namespace Switchboard.Api.Plans;

/// <summary>
/// The plans Switchboard has read (#168), in the shape the Plan tab reads (frontend/app/_plan/api.ts):
/// <c>GET /api/plans</c> answers plans, starting and archived lists plus a folder example when home is known.
/// <c>GET /api/plans/{id}</c> answers one entry or 404. Read
/// only here: <see cref="PlanStart"/> starts a plan (<c>POST /api/plans</c>, #170). The guard has already checked Host and the session cookie;
/// as for every GET, Origin is not checked (ADR-0004 rule 4) and no CORS headers are sent.
/// </summary>
public static partial class PlanEndpoints
{
    public static void MapPlans(this WebApplication app)
    {
        // With the plans whose planner has not written plan.json yet, so Start shows the plan at once (#197, B2).
        app.MapGet("/api/plans", (PlanCatalog plans, IOptions<LocalServerOptions> options) =>
            Results.Json(
                new
                {
                    plans = plans.All().Select(entry => PlanView.Of(entry, options.Value.StateDirectory)),
                    starting = StartingPlans.Read(Path.Combine(options.Value.StateDirectory, "plans")),
                    archived = PlanKeepEndpoints.ReadArchived(options.Value.StateDirectory),
                    folderExample = Path.IsPathFullyQualified(options.Value.HomeDirectory)
                        ? Path.Combine(options.Value.HomeDirectory, "Projects") + "/" : null
                },
                SessionContract.JsonOptions));
        app.MapGet("/api/plans/{id}", (string id, PlanCatalog plans, IOptions<LocalServerOptions> options) =>
            PlanId.IsValid(id) && plans.Find(id) is { } entry
                ? Results.Json(PlanView.Of(entry, options.Value.StateDirectory), SessionContract.JsonOptions)
                : Results.NotFound());

        // A plan's stack review for the Plan tab (APB1 to APB6): read only, after its schema and rules.
        app.MapGet("/api/plans/{id}/outputs/{output}", ReadOutput);
    }

    private const string PlanNotThere = "This plan is no longer there. Reload the page.";
    private const string OutputNotThere = "This output is no longer there. Reload the page.";

    private static IResult ReadOutput(string id, string output, IOptions<LocalServerOptions> options, ILoggerFactory logs)
    {
        if (OperatingSystem.IsWindows())
        {
            return Error(StatusCodes.Status501NotImplemented, "Plans run on macOS and Linux only.");
        }

        if (!PlanId.IsValid(id))
        {
            return Error(StatusCodes.Status404NotFound, PlanNotThere);
        }

        // An output id is a plain name of the contract's pattern, compared exactly; it never becomes a path (APB15, APB17).
        if (!OutputId().IsMatch(output))
        {
            return Error(StatusCodes.Status404NotFound, OutputNotThere);
        }

        switch (new PlanFolder(options.Value.StateDirectory).ReadOutput(id, output))
        {
            case OutputRead.Good good:
                var shown = new
                {
                    id = good.Output.GetProperty("id"),
                    title = good.Output.GetProperty("title"),
                    kind = good.Output.GetProperty("kind"),
                    parts = good.Output.GetProperty("parts"),
                };
                return Results.Json(new { output = output == "adrs" ? (object)good.Output : shown, revision = good.Revision, review = good.Review }, SessionContract.JsonOptions);
            case OutputRead.NotThere:
                return Error(StatusCodes.Status404NotFound, OutputNotThere);
            case OutputRead.OtherKind:
                return Error(StatusCodes.Status404NotFound, "This output type cannot be shown here.");
            case OutputRead.Unreadable unreadable:
                logs.CreateLogger("Switchboard.Plans").LogWarning("An output of plan {Plan} could not be read: {Reason}.", id, unreadable.Reason);
                return Error(StatusCodes.Status409Conflict, output switch
                {
                    "adrs" => "These architecture decisions could not be read.",
                    "backlog" => "This backlog could not be read.",
                    "prd" => "This PRD could not be read.",
                    _ => "This stack review could not be read.",
                });
            case OutputRead.Changed:
                return Error(StatusCodes.Status409Conflict, "The plan changed while it was read. Try again.");
            case OutputRead.Refused refused:
                return Error(StatusCodes.Status409Conflict, refused.Problem);
            default:
                return Error(StatusCodes.Status404NotFound, PlanNotThere);
        }
    }

    private static IResult Error(int status, string message) => TypedResults.Json(new { error = message }, statusCode: status);

    [System.Text.RegularExpressions.GeneratedRegex("^[a-z0-9][a-z0-9-]{0,63}$")]
    private static partial System.Text.RegularExpressions.Regex OutputId(); // plan-state.schema.json, $defs/name
}
