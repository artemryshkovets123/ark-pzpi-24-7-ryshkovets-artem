using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using RoboStand.Core;
using RoboStand.Infrastructure;

namespace RoboStand.Api;

public sealed record RoleChange(string Role);
public sealed record QuotaChange(int DailyMinutes);
public sealed record AvailabilityChange(bool IsActive);
public sealed record ExercisePermission(bool IsAllowed);
public sealed record DeviceRegistration(Guid StandId, string Name);

public static class AdministrationEndpoints
{
    public static void MapAdministrationEndpoints(this WebApplication app)
    {
        var admin = app.MapGroup("/api/admin").RequireAuthorization(policy =>
            policy.RequireRole(RoleNames.Administrator)).WithTags("Administration");
        admin.MapGet("/users", async (RoboStandDbContext db, CancellationToken ct) =>
            Results.Ok(await db.Users.AsNoTracking().OrderBy(item => item.Email).Take(500)
                .Select(item => new { item.Id, item.Email, item.RoleName }).ToArrayAsync(ct)));
        admin.MapPut("/users/{id:guid}/role", ChangeRoleAsync);
        admin.MapPut("/users/{id:guid}/quota", ChangeQuotaAsync);
        admin.MapPut("/stands/{id:guid}/availability", ChangeStandAsync);
        admin.MapPut("/exercises/{id:guid}/permission", ChangeExerciseAsync);
        admin.MapPost("/devices", RegisterDeviceAsync);
        admin.MapPut("/devices/{id:guid}/availability", ChangeDeviceAsync);
        admin.MapGet("/configuration", async (RoboStandDbContext db, CancellationToken ct) =>
            Results.Ok(new
            {
                stands = await db.Stands.AsNoTracking().ToArrayAsync(ct),
                exercises = await db.Exercises.AsNoTracking().Include(item => item.Versions)
                    .Select(item => new
                    {
                        item.Id,
                        item.Name,
                        item.IsAllowed,
                        versions = item.Versions.Select(version => new { version.Id, version.Version })
                    })
                    .ToArrayAsync(ct),
                quotas = await db.QuotaSettings.AsNoTracking().Select(item => new
                { item.UserId, item.DailyMinutes }).ToArrayAsync(ct)
            }));
    }

    private static async Task<IResult> ChangeRoleAsync(Guid id, RoleChange request,
        HttpContext context, RoboStandDbContext db, IClock clock, CancellationToken ct)
    {
        if (id == context.User.UserId() || request.Role is not (RoleNames.Developer
            or RoleNames.Operator or RoleNames.Administrator or RoleNames.Blocked))
        {
            return Results.BadRequest(new { error = "Invalid role or self-change." });
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await WriteGate.LockAsync(db, ct);
        AppUser? user = await db.Users.FindAsync([id], ct);
        if (user is null)
        {
            return Results.NotFound();
        }

        user.RoleName = request.Role;
        WriteGate.Audit(db, context.User.UserId(), "RoleChanged", "User", id, clock.UtcNow);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> ChangeQuotaAsync(Guid id, QuotaChange request,
        HttpContext context, RoboStandDbContext db, IClock clock, CancellationToken ct)
    {
        if (request.DailyMinutes is < 1 or > 1440)
        {
            return Results.BadRequest(new { error = "Quota must be 1–1440 minutes." });
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await WriteGate.LockAsync(db, ct);
        if (!await db.Users.AnyAsync(item => item.Id == id, ct))
        {
            return Results.NotFound();
        }

        QuotaSetting? quota = await db.QuotaSettings.FindAsync([id], ct);
        if (quota is null)
        {
            quota = new QuotaSetting { UserId = id };
            db.QuotaSettings.Add(quota);
        }

        quota.DailyMinutes = request.DailyMinutes;
        WriteGate.Audit(db, context.User.UserId(), "QuotaChanged", "User", id, clock.UtcNow);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> ChangeStandAsync(Guid id, AvailabilityChange request,
        HttpContext context, RoboStandDbContext db, IClock clock, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await WriteGate.LockAsync(db, ct);
        Stand? stand = await db.Stands.FindAsync([id], ct);
        if (stand is null)
        {
            return Results.NotFound();
        }

        stand.IsActive = request.IsActive;
        WriteGate.Audit(db, context.User.UserId(), "StandAvailabilityChanged", "Stand", id, clock.UtcNow);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> ChangeExerciseAsync(Guid id, ExercisePermission request,
        HttpContext context, RoboStandDbContext db, IClock clock, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await WriteGate.LockAsync(db, ct);
        Exercise? exercise = await db.Exercises.FindAsync([id], ct);
        if (exercise is null)
        {
            return Results.NotFound();
        }

        exercise.IsAllowed = request.IsAllowed;
        WriteGate.Audit(db, context.User.UserId(), "ExercisePermissionChanged", "Exercise", id, clock.UtcNow);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> RegisterDeviceAsync(DeviceRegistration request,
        HttpContext context, RoboStandDbContext db, IClock clock, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Length > 120)
        {
            return Results.BadRequest();
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await WriteGate.LockAsync(db, ct);
        if (!await db.Stands.AnyAsync(item => item.Id == request.StandId, ct))
        {
            return Results.NotFound();
        }

        string key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var device = new IoTDevice
        {
            Id = Guid.NewGuid(),
            StandId = request.StandId,
            Name = request.Name.Trim(),
            KeyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))),
            CreatedAtUtc = clock.UtcNow
        };
        db.IoTDevices.Add(device);
        WriteGate.Audit(db, context.User.UserId(), "DeviceRegistered", "IoTDevice", device.Id, clock.UtcNow);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.Ok(new { device.Id, key });
    }

    private static async Task<IResult> ChangeDeviceAsync(Guid id, AvailabilityChange request,
        HttpContext context, RoboStandDbContext db, IClock clock, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await WriteGate.LockAsync(db, ct);
        IoTDevice? device = await db.IoTDevices.FindAsync([id], ct);
        if (device is null)
        {
            return Results.NotFound();
        }

        device.IsActive = request.IsActive;
        WriteGate.Audit(db, context.User.UserId(), "DeviceAvailabilityChanged", "IoTDevice", id, clock.UtcNow);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.NoContent();
    }
}
