using Byohar.Persistance.Contexts;

namespace Byohar.Api.Extensions;

/// <summary>For Docker, load balancers and uptime checks. They say only "is it working", never why not.</summary>
public static class HealthEndpoints
{
    public static void MapHealth(this WebApplication app)
    {
        // The process answers. A failure here means: restart it.
        app.MapGet("/health/live", () => Results.Ok(new { status = "ok" })).ExcludeFromDescription();

        // The database answers too. A failure here means: send no visitors yet.
        app.MapGet("/health/ready", async (ApplicationDbContext db, CancellationToken ct) =>
            await db.Database.CanConnectAsync(ct)
                ? Results.Ok(new { status = "ok" })
                : Results.Json(new { status = "database unavailable" }, statusCode: StatusCodes.Status503ServiceUnavailable))
            .ExcludeFromDescription();
    }
}
