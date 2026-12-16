using Microsoft.EntityFrameworkCore;
using RoboStand.Core;
using RoboStand.Infrastructure;

namespace RoboStand.Api;

public static class CatalogEndpoints
{
    public static void MapCatalogEndpoints(this WebApplication app)
    {
        app.MapGet("/api/exercises", async (RoboStandDbContext db,
            CancellationToken cancellationToken) =>
        {
            Exercise[] exercises = await db.Exercises.AsNoTracking()
                .Include(item => item.Versions)
                .Where(item => item.IsAllowed)
                .OrderBy(item => item.Name)
                .ToArrayAsync(cancellationToken);
            return Results.Ok(exercises.Select(item => new ExerciseResponse(item.Id,
                item.Name, item.Versions.Select(version => version.Version).Order().ToArray())
            {
                VersionDetails = item.Versions.Select(version => new ExerciseVersionResponse(
                    version.Id, version.Version, version.ParameterSchemaJson)).ToArray()
            }));
        }).WithTags("Exercises");

        var runs = app.MapGroup("/api/runs").RequireAuthorization().WithTags("Runs");
        runs.MapGet("/", async (HttpContext context, RoboStandDbContext db,
            CancellationToken cancellationToken) =>
        {
            Guid userId = context.User.UserId();
            RunResponse[] items = await db.ExerciseRuns.AsNoTracking()
                .Where(item => item.Reservation!.UserId == userId)
                .OrderByDescending(item => item.CreatedAtUtc)
                .Select(item => new RunResponse(item.Id, item.ReservationId,
                    item.ExerciseVersionId, item.Status, item.ResultJson, item.CreatedAtUtc))
                .ToArrayAsync(cancellationToken);
            return Results.Ok(items);
        });
        runs.MapGet("/{id:guid}", GetRunAsync);
        runs.MapGet("/{id:guid}/telemetry", GetTelemetryAsync);

        app.MapGet("/api/admin/audit", async (RoboStandDbContext db,
            CancellationToken cancellationToken) =>
        {
            var events = await db.AuditEvents.AsNoTracking()
                .OrderByDescending(item => item.AtUtc)
                .Take(100)
                .Select(item => new
                {
                    item.Id,
                    item.UserId,
                    item.Action,
                    item.EntityType,
                    item.EntityId,
                    item.AtUtc
                })
                .ToArrayAsync(cancellationToken);
            return Results.Ok(events);
        }).RequireAuthorization(policy => policy.RequireRole(RoleNames.Administrator))
            .WithTags("Administration");
    }

    private static async Task<IResult> GetRunAsync(Guid id, HttpContext context,
        RoboStandDbContext db, CancellationToken cancellationToken)
    {
        Guid userId = context.User.UserId();
        RunResponse? item = await db.ExerciseRuns.AsNoTracking()
            .Where(run => run.Id == id && run.Reservation!.UserId == userId)
            .Select(run => new RunResponse(run.Id, run.ReservationId,
                run.ExerciseVersionId, run.Status, run.ResultJson, run.CreatedAtUtc))
            .FirstOrDefaultAsync(cancellationToken);
        return item is null ? Results.NotFound() : Results.Ok(item);
    }

    private static async Task<IResult> GetTelemetryAsync(Guid id, HttpContext context,
        RoboStandDbContext db, CancellationToken cancellationToken)
    {
        Guid userId = context.User.UserId();
        bool ownsRun = await db.ExerciseRuns.AnyAsync(run => run.Id == id
            && run.Reservation!.UserId == userId, cancellationToken);
        if (!ownsRun)
        {
            return Results.NotFound();
        }

        TelemetryResponse[] events = await db.TelemetryEvents.AsNoTracking()
            .Where(item => item.ExerciseRunId == id)
            .OrderBy(item => item.SequenceNumber)
            .Select(item => new TelemetryResponse(item.Id, item.SequenceNumber,
                item.CapturedAtUtc, item.Metric, item.Value, item.Unit))
            .ToArrayAsync(cancellationToken);
        return Results.Ok(events);
    }
}
