using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace RoboStand.Tests;

public sealed class TestApiFactory : WebApplicationFactory<global::Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        string connection = Environment.GetEnvironmentVariable("ROBOSTAND_TEST_CONNECTION")
            ?? throw new InvalidOperationException("Set ROBOSTAND_TEST_CONNECTION.");
        var parsed = new NpgsqlConnectionStringBuilder(connection);
        if (parsed.Database != "robostand_test")
        {
            throw new InvalidOperationException("Integration tests require robostand_test.");
        }

        builder.UseEnvironment("Testing");
        builder.ConfigureLogging(logging => logging.ClearProviders());
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:RoboStand"] = connection,
                ["Jwt:Key"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)),
                ["Jwt:Issuer"] = "RoboStand.Test",
                ["Jwt:Audience"] = "RoboStand.Test"
            }));
    }
}
