using System.Text;
using Microsoft.EntityFrameworkCore;
using RoboStand.Core;
using RoboStand.Infrastructure;

namespace RoboStand.Api;

public sealed record StandStatistics(Guid StandId, decimal BookedMinutes, decimal WindowMinutes,
    decimal? UtilizationPercent, int Completed, int Terminal, decimal? SuccessPercent);

public static class StatisticsEndpoints
{
    public static void MapStatisticsEndpoints(this WebApplication app)
    {
        var admin = app.MapGroup("/api/admin/statistics").RequireAuthorization(policy =>
            policy.RequireRole(RoleNames.Administrator)).WithTags("Statistics");
        admin.MapGet("/stands/{id:guid}", async (Guid id, DateTime from, DateTime to,
            RoboStandDbContext db, CancellationToken ct) =>
        {
            if (!ValidRange(from, to))
            {
                return Results.BadRequest();
            }

            StandStatistics? stats = await CalculateAsync(id, from, to, db, ct);
            return stats is null ? Results.NotFound() : Results.Ok(stats);
        });
        admin.MapGet("/stands/{id:guid}/csv", async (Guid id, DateTime from, DateTime to,
            RoboStandDbContext db, CancellationToken ct) =>
        {
            if (!ValidRange(from, to))
            {
                return Results.BadRequest();
            }

            StandStatistics? stats = await CalculateAsync(id, from, to, db, ct);
            if (stats is null)
            {
                return Results.NotFound();
            }

            string csv = "stand_id,booked_minutes,window_minutes,utilization_percent,completed,terminal,success_percent\n"
                + FormattableString.Invariant($"{id},{stats.BookedMinutes},{stats.WindowMinutes},{stats.UtilizationPercent},{stats.Completed},{stats.Terminal},{stats.SuccessPercent}\n");
            return Results.File(Encoding.UTF8.GetBytes(csv), "text/csv; charset=utf-8", "statistics.csv");
        });
        app.MapGet("/api/runs/{id:guid}/statistics", async (Guid id, HttpContext context,
            RoboStandDbContext db, CancellationToken ct) =>
        {
            Guid user = context.User.UserId();
            ExerciseRun? run = await db.ExerciseRuns.AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == id && item.Reservation!.UserId == user, ct);
            if (run is null)
            {
                return Results.NotFound();
            }

            var measurements = await db.TelemetryEvents.AsNoTracking().Where(item => item.ExerciseRunId == id)
                .GroupBy(item => new { item.Metric, item.Unit }).Select(group => new
                {
                    group.Key.Metric,
                    group.Key.Unit,
                    Count = group.Count(),
                    Mean = group.Average(item => item.Value),
                    Min = group.Min(item => item.Value),
                    Max = group.Max(item => item.Value)
                }).ToArrayAsync(ct);
            DateTime? started = await db.AuditEvents.Where(item => item.EntityId == id
                && (item.Action == "SimulationStarted" || item.Action == "IoTSimulationStarted")).Select(item => (DateTime?)item.AtUtc).MinAsync(ct);
            decimal? durationMinutes = started.HasValue && run.EndedAtUtc.HasValue
                ? Math.Max(0m, (decimal)(run.EndedAtUtc.Value - started.Value).Ticks / TimeSpan.TicksPerMinute)
                : null;
            return Results.Ok(new { run.Id, run.Status, durationMinutes, measurements });
        }).RequireAuthorization().WithTags("Statistics");
    }

    private static bool ValidRange(DateTime from, DateTime to)
    {
        return from.Kind == DateTimeKind.Utc && to.Kind == DateTimeKind.Utc && to > from
            && to - from <= TimeSpan.FromDays(31);
    }

    private static async Task<StandStatistics?> CalculateAsync(Guid id, DateTime from, DateTime to,
        RoboStandDbContext db, CancellationToken ct)
    {
        Stand? stand = await db.Stands.AsNoTracking().FirstOrDefaultAsync(item => item.Id == id, ct);
        if (stand is null)
        {
            return null;
        }

        Reservation[] reservations = await db.Reservations.AsNoTracking().Where(item => item.StandId == id
            && item.Status == ReservationStatuses.Active && item.StartUtc < to && from < item.EndUtc)
            .ToArrayAsync(ct);
        decimal booked = reservations.Sum(item => UsageRules.MinutesWithin(item.StartUtc, item.EndUtc, from, to));
        decimal window = (decimal)(to - from).Ticks / TimeSpan.TicksPerMinute;
        string[] terminal = await db.ExerciseRuns.AsNoTracking().Where(item => item.Reservation!.StandId == id
            && item.EndedAtUtc >= from && item.EndedAtUtc < to
            && (item.Status == "Completed" || item.Status == "Failed" || item.Status == "Cancelled"))
            .Select(item => item.Status).ToArrayAsync(ct);
        int completed = terminal.Count(item => item == "Completed");
        // No maintenance history exists yet: report booked/window, not physical utilization.
        return new StandStatistics(id, booked, window, stand.IsActive ? UsageRules.Percentage(booked, window) : null,
            completed, terminal.Length, UsageRules.Percentage(completed, terminal.Length));
    }
}
