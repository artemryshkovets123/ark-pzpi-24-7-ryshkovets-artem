using Microsoft.EntityFrameworkCore;
using RoboStand.Core;
using RoboStand.Infrastructure;

namespace RoboStand.Api;

internal static class WriteGate
{
    // A transaction-level PostgreSQL lock serializes the small prototype's business mutations.
    public static Task<int> LockAsync(RoboStandDbContext db, CancellationToken cancellationToken)
    {
        return db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(6043003)", cancellationToken);
    }

    public static void Audit(RoboStandDbContext db, Guid? user, string action, string entity,
        Guid id, DateTime now)
    {
        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid(),
            UserId = user,
            Action = action,
            EntityType = entity,
            EntityId = id,
            AtUtc = now
        });
    }
}
