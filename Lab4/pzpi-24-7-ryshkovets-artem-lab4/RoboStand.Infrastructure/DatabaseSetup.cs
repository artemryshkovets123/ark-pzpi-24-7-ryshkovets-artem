using Microsoft.EntityFrameworkCore;
using RoboStand.Core;

namespace RoboStand.Infrastructure;

public sealed class SystemClock : IClock
{
    public DateTime UtcNow => DateTime.UtcNow;
}

public static class DatabaseSetup
{
    public static async Task SeedAsync(RoboStandDbContext db, CancellationToken cancellationToken)
    {
        foreach (string roleName in new[] { RoleNames.Developer, RoleNames.Operator, RoleNames.Administrator, RoleNames.Blocked })
        {
            if (!await db.Roles.AnyAsync(role => role.Name == roleName, cancellationToken))
            {
                db.Roles.Add(new Role { Name = roleName });
            }
        }

        if (!await db.Stands.AnyAsync(cancellationToken))
        {
            db.Stands.AddRange(
                new Stand { Id = Guid.Parse("10000000-0000-0000-0000-000000000001"), Name = "RoboStand A" },
                new Stand { Id = Guid.Parse("10000000-0000-0000-0000-000000000002"), Name = "RoboStand B" });
        }

        if (!await db.Exercises.AnyAsync(cancellationToken))
        {
            db.Exercises.Add(new Exercise
            {
                Id = Guid.Parse("20000000-0000-0000-0000-000000000001"),
                Name = "Діагностика датчиків (демо)",
                IsAllowed = true,
                Versions =
                [
                    new ExerciseVersion
                    {
                        Id = Guid.Parse("30000000-0000-0000-0000-000000000001"),
                        Version = "1.0",
                        ParameterSchemaJson = "{}"
                    }
                ]
            });
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
