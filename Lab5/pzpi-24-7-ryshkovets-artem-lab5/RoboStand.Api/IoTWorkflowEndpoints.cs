using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RoboStand.Core;
using RoboStand.Infrastructure;

namespace RoboStand.Api;

public sealed record DeviceStartRequest(bool ZoneClear);
public sealed record DeviceFinishRequest(bool Success, bool Stopped);

public static class IoTWorkflowEndpoints
{
    public static void MapIoTWorkflowEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/iot").WithTags("IoT simulation");
        group.MapGet("/tasks", GetTaskAsync);
        group.MapPost("/runs/{id:guid}/start", StartAsync);
        group.MapGet("/runs/{id:guid}/permission", PermissionAsync);
        group.MapPost("/runs/{id:guid}/telemetry", TelemetryAsync);
        group.MapPost("/runs/{id:guid}/finish", FinishAsync);
    }

    internal static async Task<IoTDevice?> AuthenticateAsync(HttpContext context, RoboStandDbContext db,
        CancellationToken ct)
    {
        if (!Guid.TryParse(context.Request.Headers["X-Device-Id"], out Guid id)
            || !context.Request.Headers.TryGetValue("X-Device-Key", out var key)
            || key.Count != 1 || string.IsNullOrWhiteSpace(key[0]) || key[0]!.Length > 256)
        {
            return null;
        }

        IoTDevice? device = await db.IoTDevices.AsNoTracking().FirstOrDefaultAsync(item =>
            item.Id == id && item.IsActive, ct);
        return device is not null && CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(key[0]!)), Convert.FromHexString(device.KeyHash))
            ? device : null;
    }

    // The current schema stores the simulation assignment in run metadata, not a new table.
    internal static Guid? AssignedDevice(ExerciseRun run)
    {
        if (run.ResultJson is null)
        {
            return null;
        }

        using JsonDocument document = JsonDocument.Parse(run.ResultJson);
        return document.RootElement.TryGetProperty("deviceId", out JsonElement value)
            && value.ValueKind == JsonValueKind.String && value.TryGetGuid(out Guid id) ? id : null;
    }

    private static Task<LocalConfirmation?> ConfirmationAsync(RoboStandDbContext db, Guid id,
        DateTime now, CancellationToken ct)
    {
        return db.LocalConfirmations.Where(item => item.ExerciseRunId == id && item.UsedAtUtc == null
            && item.ExpiresAtUtc > now && (item.OperatorUser!.RoleName == RoleNames.Operator
                || item.OperatorUser.RoleName == RoleNames.Administrator))
            .OrderByDescending(item => item.ConfirmedAtUtc).FirstOrDefaultAsync(ct);
    }

    private static async Task<IResult> GetTaskAsync(HttpContext context, RoboStandDbContext db,
        IClock clock, CancellationToken ct)
    {
        IoTDevice? device = await AuthenticateAsync(context, db, ct);
        if (device is null)
        {
            return Results.Unauthorized();
        }

        DateTime now = clock.UtcNow;
        ExerciseRun[] candidates = await WorkflowEndpoints.WithContext(db).AsNoTracking()
            .Where(item => item.Reservation!.StandId == device.StandId && item.Status == "Confirmed")
            .OrderBy(item => item.CreatedAtUtc).ToArrayAsync(ct);
        foreach (ExerciseRun run in candidates)
        {
            if (WorkflowEndpoints.IsPermitted(run, now) && await ConfirmationAsync(db, run.Id, now, ct) is not null)
            {
                return Results.Ok(new
                {
                    run.Id,
                    run.ExerciseVersionId,
                    run.Reservation!.EndUtc,
                    parameters = JsonSerializer.Deserialize<JsonElement>(run.ParametersJson),
                    mode = "simulation"
                });
            }
        }

        return Results.NoContent();
    }

    private static async Task<IResult> StartAsync(Guid id, DeviceStartRequest request, HttpContext context,
        RoboStandDbContext db, IClock clock, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await WriteGate.LockAsync(db, ct);
        IoTDevice? device = await AuthenticateAsync(context, db, ct);
        if (device is null)
        {
            return Results.Unauthorized();
        }

        ExerciseRun? run = await WorkflowEndpoints.WithContext(db).FirstOrDefaultAsync(item => item.Id == id
            && item.Reservation!.StandId == device.StandId, ct);
        if (run is null)
        {
            return Results.NotFound();
        }

        DateTime now = clock.UtcNow;
        LocalConfirmation? confirmation = await ConfirmationAsync(db, id, now, ct);
        if (!request.ZoneClear || run.Status != "Confirmed" || confirmation is null
            || !WorkflowEndpoints.IsPermitted(run, now))
        {
            return Results.Conflict();
        }

        confirmation.UsedAtUtc = now;
        run.Status = "Running";
        run.ResultJson = JsonSerializer.Serialize(new { mode = "iot-simulation", deviceId = device.Id });
        WriteGate.Audit(db, null, "IoTSimulationStarted", "ExerciseRun", id, now);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.Ok(new { run.Id, run.Status, run.Reservation!.EndUtc });
    }

    private static async Task<IResult> PermissionAsync(Guid id, HttpContext context,
        RoboStandDbContext db, IClock clock, CancellationToken ct)
    {
        IoTDevice? device = await AuthenticateAsync(context, db, ct);
        if (device is null)
        {
            return Results.Unauthorized();
        }

        ExerciseRun? run = await WorkflowEndpoints.WithContext(db).AsNoTracking().FirstOrDefaultAsync(item =>
            item.Id == id && item.Reservation!.StandId == device.StandId, ct);
        if (run is null || AssignedDevice(run) != device.Id)
        {
            return Results.NotFound();
        }

        return Results.Ok(new
        {
            allowed = run.Status == "Running" && WorkflowEndpoints.IsPermitted(run, clock.UtcNow),
            run.Status,
            run.Reservation!.EndUtc
        });
    }

    private static Task<IResult> TelemetryAsync(Guid id, TelemetryBatch request, HttpContext context,
        RoboStandDbContext db, IClock clock, CancellationToken ct)
    {
        return WorkflowEndpoints.StoreTelemetryAsync(id, request, context, db, clock, ct, true);
    }

    private static async Task<IResult> FinishAsync(Guid id, DeviceFinishRequest request, HttpContext context,
        RoboStandDbContext db, IClock clock, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await WriteGate.LockAsync(db, ct);
        IoTDevice? device = await AuthenticateAsync(context, db, ct);
        if (device is null)
        {
            return Results.Unauthorized();
        }

        ExerciseRun? run = await WorkflowEndpoints.WithContext(db).FirstOrDefaultAsync(item => item.Id == id
            && item.Reservation!.StandId == device.StandId, ct);
        if (run is null || AssignedDevice(run) != device.Id)
        {
            return Results.NotFound();
        }

        if (run.Status is "Completed" or "Cancelled" or "Failed")
        {
            return Results.Ok(new { run.Id, run.Status });
        }

        if (run.Status != "Running")
        {
            return Results.Conflict();
        }

        DateTime now = clock.UtcNow;
        run.Status = request.Stopped || !WorkflowEndpoints.IsPermitted(run, now) ? "Cancelled"
            : request.Success ? "Completed" : "Failed";
        run.EndedAtUtc = now < run.Reservation!.EndUtc ? now : run.Reservation.EndUtc;
        run.ResultJson = JsonSerializer.Serialize(new { mode = "iot-simulation", deviceId = device.Id, status = run.Status });
        WriteGate.Audit(db, null, "IoTSimulationFinished", "ExerciseRun", id, now);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.Ok(new { run.Id, run.Status });
    }
}
