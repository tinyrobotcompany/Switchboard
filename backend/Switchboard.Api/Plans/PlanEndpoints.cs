using Microsoft.Extensions.Options;
using Switchboard.Api.Security;
using Switchboard.Application.Plans;
using Switchboard.Domain.Plans;

namespace Switchboard.Api.Plans;

/// <summary>
/// The plans Switchboard has read (#168), in the shape the Plan tab reads (frontend/app/_plan/api.ts):
/// <c>GET /api/plans</c> answers <c>{ plans: [PlanEntry], starting: [StartingPlan] }</c>, and <c>GET /api/plans/{id}</c> one entry or 404. Read
/// only here: <see cref="PlanStart"/> starts a plan (<c>POST /api/plans</c>, #170). The guard has already checked Host and the session cookie;
/// as for every GET, Origin is not checked (ADR-0004 rule 4) and no CORS headers are sent.
/// </summary>
public static class PlanEndpoints
{
    public static void MapPlans(this WebApplication app)
    {
        // With the plans whose planner has not written plan.json yet, so Start shows the plan at once (#197, B2).
        app.MapGet("/api/plans", (PlanCatalog plans, IOptions<LocalServerOptions> options) =>
            Results.Json(
                new { plans = plans.All().Select(entry => PlanView.Of(entry, options.Value.StateDirectory)), starting = StartingPlans.Read(Path.Combine(options.Value.StateDirectory, "plans")), archived = PlanKeepEndpoints.ReadArchived(options.Value.StateDirectory) },
                SessionContract.JsonOptions));
        app.MapGet("/api/plans/{id}", (string id, PlanCatalog plans, IOptions<LocalServerOptions> options) =>
            PlanId.IsValid(id) && plans.Find(id) is { } entry
                ? Results.Json(PlanView.Of(entry, options.Value.StateDirectory), SessionContract.JsonOptions)
                : Results.NotFound());
    }
}
