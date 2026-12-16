using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RoboStand.Core;
using RoboStand.Infrastructure;

namespace RoboStand.Api;

public sealed record CreateRunRequest(Guid ReservationId, Guid ExerciseVersionId, JsonElement Parameters);
public sealed record ConfirmRunRequest(bool ZoneClear);
public sealed record FinishRunRequest(bool Success);
public sealed record Measurement(Guid Id, long SequenceNumber, DateTime CapturedAtUtc,
    string Metric, decimal Value, string Unit);
public sealed record TelemetryBatch(Measurement[] Events);

public static class WorkflowEndpoints
{
    private static readonly Guid DemoVersion = Guid.Parse("30000000-0000-0000-0000-000000000001");

    public static void MapWorkflowEndpoints(this WebApplication app)
    {
        app.MapPost("/api/runs", CreateAsync).RequireAuthorization().WithTags("Runs");
        var operations = app.MapGroup("/api/operator/runs").RequireAuthorization(policy =>
            policy.RequireRole(RoleNames.Operator, RoleNames.Administrator)).WithTags("Simulation");
        operations.MapPost("/{id:guid}/confirm", ConfirmAsync);
        operations.MapPost("/{id:guid}/simulate-start", StartAsync);
        operations.MapPost("/{id:guid}/simulate-finish", FinishAsync);
        operations.MapPost("/{id:guid}/simulate-telemetry", TelemetryAsync);
        operations.MapPost("/{id:guid}/cancel", CancelAsync);
    }

    internal static bool IsPermitted(ExerciseRun run, DateTime now)
    {
        Reservation reservation = run.Reservation!;
        return reservation.Status == ReservationStatuses.Active && reservation.StartUtc <= now
            && now < reservation.EndUtc && reservation.Stand!.IsActive
            && reservation.User!.RoleName != RoleNames.Blocked
            && run.ExerciseVersion!.Exercise!.IsAllowed && run.ExerciseVersionId == DemoVersion;
    }

    internal static IQueryable<ExerciseRun> WithContext(RoboStandDbContext db)
    {
        return db.ExerciseRuns.Include(item => item.Reservation).ThenInclude(item => item!.Stand)
            .Include(item => item.Reservation).ThenInclude(item => item!.User)
            .Include(item => item.ExerciseVersion).ThenInclude(item => item!.Exercise);
    }

    private static async Task<IResult> CreateAsync(CreateRunRequest request, HttpContext context,
        RoboStandDbContext db, IClock clock, CancellationToken ct)
    {
        if (request.ExerciseVersionId != DemoVersion || request.Parameters.ValueKind != JsonValueKind.Object
            || request.Parameters.EnumerateObject().Any())
        {
            return Results.BadRequest(new { error = "The demo exercise accepts only an empty JSON object." });
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await WriteGate.LockAsync(db, ct);
        DateTime now = clock.UtcNow;
        Guid user = context.User.UserId();
        Reservation? reservation = await db.Reservations.Include(item => item.Stand)
            .Include(item => item.User).FirstOrDefaultAsync(item => item.Id == request.ReservationId
                && item.UserId == user, ct);
        if (reservation is null)
        {
            return Results.NotFound();
        }

        ExerciseVersion? version = await db.ExerciseVersions.Include(item => item.Exercise)
            .FirstOrDefaultAsync(item => item.Id == request.ExerciseVersionId, ct);
        if (version is null)
        {
            return Results.NotFound();
        }

        var run = new ExerciseRun
        {
            Id = Guid.NewGuid(),
            ReservationId = reservation.Id,
            Reservation = reservation,
            ExerciseVersionId = version.Id,
            ExerciseVersion = version,
            ParametersJson = "{}",
            Status = "Pending",
            CreatedAtUtc = now
        };
        if (!IsPermitted(run, now) || await db.ExerciseRuns.AnyAsync(item =>
            item.Reservation!.StandId == reservation.StandId && item.Reservation.EndUtc > now
            && (item.Status == "Pending" || item.Status == "Confirmed" || item.Status == "Running"), ct))
        {
            return Results.Conflict(new { error = "No active permission or another run exists." });
        }

        db.ExerciseRuns.Add(run);
        WriteGate.Audit(db, user, "RunCreated", "ExerciseRun", run.Id, now);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.Created($"/api/runs/{run.Id}", new { run.Id, run.Status });
    }

    private static async Task<IResult> ConfirmAsync(Guid id, ConfirmRunRequest request, HttpContext context,
        RoboStandDbContext db, IClock clock, CancellationToken ct)
    {
        if (!request.ZoneClear)
        {
            return Results.BadRequest(new { error = "Simulated local confirmation required." });
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await WriteGate.LockAsync(db, ct);
        ExerciseRun? run = await WithContext(db).FirstOrDefaultAsync(item => item.Id == id, ct);
        DateTime now = clock.UtcNow;
        if (run is null)
        {
            return Results.NotFound();
        }

        if (!IsPermitted(run, now) || run.Status is not ("Pending" or "Confirmed"))
        {
            return Results.Conflict();
        }

        // A new confirmation invalidates earlier unused confirmations.
        LocalConfirmation[] previous = await db.LocalConfirmations.Where(item => item.ExerciseRunId == id
            && item.UsedAtUtc == null && item.ExpiresAtUtc > now).ToArrayAsync(ct);
        foreach (LocalConfirmation item in previous)
        {
            item.UsedAtUtc = now;
        }

        DateTime expiry = now.AddMinutes(2) < run.Reservation!.EndUtc
            ? now.AddMinutes(2) : run.Reservation.EndUtc;
        var confirmation = new LocalConfirmation
        {
            Id = Guid.NewGuid(),
            ExerciseRunId = id,
            OperatorUserId = context.User.UserId(),
            ConfirmedAtUtc = now,
            ExpiresAtUtc = expiry
        };
        db.LocalConfirmations.Add(confirmation);
        run.Status = "Confirmed";
        WriteGate.Audit(db, context.User.UserId(), "SimulationConfirmed", "ExerciseRun", id, now);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.Ok(new { confirmation.Id, confirmation.ExpiresAtUtc, run.Status });
    }

    private static async Task<IResult> StartAsync(Guid id, HttpContext context,
        RoboStandDbContext db, IClock clock, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await WriteGate.LockAsync(db, ct);
        ExerciseRun? run = await WithContext(db).FirstOrDefaultAsync(item => item.Id == id, ct);
        DateTime now = clock.UtcNow;
        if (run is null)
        {
            return Results.NotFound();
        }

        LocalConfirmation? confirmation = await db.LocalConfirmations.Where(item => item.ExerciseRunId == id
            && item.UsedAtUtc == null && item.ExpiresAtUtc > now
            && (item.OperatorUser!.RoleName == RoleNames.Operator
                || item.OperatorUser.RoleName == RoleNames.Administrator))
            .OrderByDescending(item => item.ConfirmedAtUtc).FirstOrDefaultAsync(ct);
        if (run.Status != "Confirmed" || !IsPermitted(run, now) || confirmation is null)
        {
            return Results.Conflict(new { error = "Active reservation and unused confirmation required." });
        }

        confirmation.UsedAtUtc = now;
        run.Status = "Running";
        WriteGate.Audit(db, context.User.UserId(), "SimulationStarted", "ExerciseRun", id, now);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.Ok(new { run.Id, run.Status, mode = "simulation" });
    }

    private static async Task<IResult> FinishAsync(Guid id, FinishRunRequest request, HttpContext context,
        RoboStandDbContext db, IClock clock, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await WriteGate.LockAsync(db, ct);
        ExerciseRun? run = await WithContext(db).FirstOrDefaultAsync(item => item.Id == id, ct);
        if (run is null)
        {
            return Results.NotFound();
        }

        if (run.Status != "Running" || IoTWorkflowEndpoints.AssignedDevice(run) is not null)
        {
            return Results.Conflict();
        }

        DateTime now = clock.UtcNow;
        run.Status = !IsPermitted(run, now) ? "Cancelled" : request.Success ? "Completed" : "Failed";
        run.EndedAtUtc = now < run.Reservation!.EndUtc ? now : run.Reservation.EndUtc;
        run.ResultJson = JsonSerializer.Serialize(new { mode = "simulation", status = run.Status });
        WriteGate.Audit(db, context.User.UserId(), "SimulationFinished", "ExerciseRun", id, now);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.Ok(new { run.Id, run.Status });
    }

    private static async Task<IResult> CancelAsync(Guid id, HttpContext context,
        RoboStandDbContext db, IClock clock, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await WriteGate.LockAsync(db, ct);
        ExerciseRun? run = await db.ExerciseRuns.FindAsync([id], ct);
        if (run is null)
        {
            return Results.NotFound();
        }

        if (run.Status is not ("Pending" or "Confirmed" or "Running"))
        {
            return Results.Conflict();
        }

        run.Status = "Cancelled";
        run.EndedAtUtc = clock.UtcNow;
        WriteGate.Audit(db, context.User.UserId(), "RunCancelled", "ExerciseRun", id, clock.UtcNow);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> TelemetryAsync(Guid id, TelemetryBatch request, HttpContext context,
        RoboStandDbContext db, IClock clock, CancellationToken ct)
    {
        return await StoreTelemetryAsync(id, request, context, db, clock, ct, false);
    }

    internal static async Task<IResult> StoreTelemetryAsync(Guid id, TelemetryBatch request, HttpContext context,
        RoboStandDbContext db, IClock clock, CancellationToken ct, bool deviceMode)
    {
        if (request.Events is null || request.Events.Length is < 1 or > 100
            || request.Events.Any(item => item is null || item.Id == Guid.Empty || item.SequenceNumber < 0
                || item.CapturedAtUtc.Kind != DateTimeKind.Utc || string.IsNullOrWhiteSpace(item.Metric)
                || item.Metric.Length > 80 || string.IsNullOrWhiteSpace(item.Unit) || item.Unit.Length > 24
                || item.Value < -99999999999999m || item.Value > 99999999999999m
                || decimal.Round(item.Value, 4) != item.Value))
        {
            return Results.BadRequest(new { error = "Invalid telemetry batch." });
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await WriteGate.LockAsync(db, ct);
        IoTDevice? device = deviceMode ? await IoTWorkflowEndpoints.AuthenticateAsync(context, db, ct) : null;
        if (deviceMode && device is null)
        {
            return Results.Unauthorized();
        }

        ExerciseRun? run = await WithContext(db).FirstOrDefaultAsync(item => item.Id == id, ct);
        if (run is null)
        {
            return Results.NotFound();
        }

        if (deviceMode && (device!.StandId != run.Reservation!.StandId
            || IoTWorkflowEndpoints.AssignedDevice(run) != device!.Id))
        {
            return Results.NotFound();
        }

        if (!deviceMode && IoTWorkflowEndpoints.AssignedDevice(run) is not null)
        {
            return Results.Conflict();
        }

        DateTime now = clock.UtcNow;
        int accepted = 0;
        int duplicates = 0;
        foreach (Measurement item in request.Events)
        {
            // Compare both unique identities, including events queued earlier in this batch.
            TelemetryEvent? existing = db.TelemetryEvents.Local.FirstOrDefault(value => value.Id == item.Id
                || (value.ExerciseRunId == id && value.SequenceNumber == item.SequenceNumber))
                ?? await db.TelemetryEvents.FirstOrDefaultAsync(value => value.Id == item.Id
                    || (value.ExerciseRunId == id && value.SequenceNumber == item.SequenceNumber), ct);
            if (existing is not null)
            {
                if (existing.Id != item.Id || existing.ExerciseRunId != id
                    || existing.SequenceNumber != item.SequenceNumber || existing.CapturedAtUtc != item.CapturedAtUtc
                    || existing.IoTDeviceId != device?.Id || existing.Metric != item.Metric || existing.Value != item.Value || existing.Unit != item.Unit)
                {
                    return Results.Conflict(new { error = "Telemetry identity conflict." });
                }

                duplicates++;
                continue;
            }

            if (run.Status != "Running" || !IsPermitted(run, now)
                || item.CapturedAtUtc < run.Reservation!.StartUtc || item.CapturedAtUtc > now
                || item.CapturedAtUtc.Ticks % 10 != 0)
            {
                return Results.Conflict(new { error = "No active simulation or invalid timestamp (microsecond precision)." });
            }

            db.TelemetryEvents.Add(new TelemetryEvent
            {
                Id = item.Id,
                ExerciseRunId = id,
                StandId = run.Reservation.StandId,
                IoTDeviceId = device?.Id,
                SequenceNumber = item.SequenceNumber,
                CapturedAtUtc = item.CapturedAtUtc,
                Metric = item.Metric,
                Value = item.Value,
                Unit = item.Unit
            });
            accepted++;
        }

        if (accepted > 0)
        {
            WriteGate.Audit(db, deviceMode ? null : context.User.UserId(),
                deviceMode ? "IoTTelemetryAccepted" : "SimulationTelemetryAccepted", "ExerciseRun", id, now);
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.Ok(new { accepted, duplicates });
    }
}
