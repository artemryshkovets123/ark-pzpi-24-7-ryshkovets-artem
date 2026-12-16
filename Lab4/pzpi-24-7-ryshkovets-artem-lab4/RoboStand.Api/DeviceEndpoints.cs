using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using RoboStand.Core;
using RoboStand.Infrastructure;

namespace RoboStand.Api;

public static class DeviceEndpoints
{
    public static void MapDeviceEndpoints(this WebApplication app)
    {
        app.MapGet("/api/iot/stands/{standId:guid}/status", GetStandStatusAsync)
            .WithTags("IoT");
    }

    private static async Task<IResult> GetStandStatusAsync(Guid standId,
        HttpContext context, RoboStandDbContext db, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(context.Request.Headers["X-Device-Id"], out Guid deviceId)
            || !context.Request.Headers.TryGetValue("X-Device-Key", out var keyHeader)
            || keyHeader.Count != 1 || string.IsNullOrWhiteSpace(keyHeader[0]))
        {
            return Results.Unauthorized();
        }

        IoTDevice? device = await db.IoTDevices.AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == deviceId && item.IsActive,
                cancellationToken);
        if (device is null)
        {
            return Results.Unauthorized();
        }

        byte[] presentedHash = SHA256.HashData(Encoding.UTF8.GetBytes(keyHeader[0]!));
        byte[] storedHash = Convert.FromHexString(device.KeyHash);
        if (!CryptographicOperations.FixedTimeEquals(presentedHash, storedHash))
        {
            return Results.Unauthorized();
        }

        if (device.StandId != standId)
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        Stand? stand = await db.Stands.AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == standId, cancellationToken);
        return stand is null ? Results.NotFound()
            : Results.Ok(new StandResponse(stand.Id, stand.Name, stand.IsActive));
    }
}
