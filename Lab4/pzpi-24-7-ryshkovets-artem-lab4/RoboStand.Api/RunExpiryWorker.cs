using Microsoft.EntityFrameworkCore;
using RoboStand.Core;
using RoboStand.Infrastructure;

namespace RoboStand.Api;

public sealed class RunExpiryWorker(IServiceScopeFactory scopes, ILogger<RunExpiryWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                using IServiceScope scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<RoboStandDbContext>();
                DateTime now = scope.ServiceProvider.GetRequiredService<IClock>().UtcNow;
                await using var transaction = await db.Database.BeginTransactionAsync(stoppingToken);
                await WriteGate.LockAsync(db, stoppingToken);
                ExerciseRun[] expired = await db.ExerciseRuns.Include(item => item.Reservation)
                    .Where(item => (item.Status == "Pending" || item.Status == "Confirmed" || item.Status == "Running")
                        && (item.Reservation!.EndUtc <= now || item.Reservation.Status != ReservationStatuses.Active
                            || !item.Reservation.Stand!.IsActive || item.Reservation.User!.RoleName == RoleNames.Blocked
                            || !item.ExerciseVersion!.Exercise!.IsAllowed)).ToArrayAsync(stoppingToken);
                // Device revocation is checked even while the reservation remains valid.
                var expiredIds = expired.Select(item => item.Id).ToHashSet();
                ExerciseRun[] running = await db.ExerciseRuns.Include(item => item.Reservation)
                    .Where(item => item.Status == "Running").ToArrayAsync(stoppingToken);
                var activeDevices = (await db.IoTDevices.AsNoTracking().Where(item => item.IsActive)
                    .Select(item => item.Id).ToArrayAsync(stoppingToken)).ToHashSet();
                IEnumerable<ExerciseRun> revoked = running.Where(item => !expiredIds.Contains(item.Id)
                    && IoTWorkflowEndpoints.AssignedDevice(item) is Guid deviceId && !activeDevices.Contains(deviceId));
                foreach (ExerciseRun run in expired.Concat(revoked))
                {
                    run.Status = "Cancelled";
                    run.EndedAtUtc = now < run.Reservation!.EndUtc ? now : run.Reservation.EndUtc;
                    WriteGate.Audit(db, null, "SimulationPermissionExpired", "ExerciseRun", run.Id, now);
                }

                await db.SaveChangesAsync(stoppingToken);
                await transaction.CommitAsync(stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(exception, "Simulation expiry check failed.");
            }
        }
    }
}
