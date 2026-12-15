using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace RoboStand.Infrastructure;

public sealed class RoboStandDbContextFactory : IDesignTimeDbContextFactory<RoboStandDbContext>
{
    public RoboStandDbContext CreateDbContext(string[] args)
    {
        string connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__RoboStand")
            ?? throw new InvalidOperationException("Set ConnectionStrings__RoboStand for EF migrations.");

        var options = new DbContextOptionsBuilder<RoboStandDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        return new RoboStandDbContext(options);
    }
}
