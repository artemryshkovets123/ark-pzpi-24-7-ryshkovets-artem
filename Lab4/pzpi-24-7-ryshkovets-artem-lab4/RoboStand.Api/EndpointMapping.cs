using System.Security.Claims;

namespace RoboStand.Api;

public static class EndpointMapping
{
    public static void MapRoboStandEndpoints(this WebApplication app)
    {
        app.MapHealthEndpoints();
        app.MapAuthEndpoints();
        app.MapStandAndReservationEndpoints();
        app.MapCatalogEndpoints();
        app.MapDeviceEndpoints();
        app.MapIoTWorkflowEndpoints();
        app.MapAdministrationEndpoints();
        app.MapWorkflowEndpoints();
        app.MapStatisticsEndpoints();
    }

    public static Guid UserId(this ClaimsPrincipal user)
    {
        return Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
    }
}
