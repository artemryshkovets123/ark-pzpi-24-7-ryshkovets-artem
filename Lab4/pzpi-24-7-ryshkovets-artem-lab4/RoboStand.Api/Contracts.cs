namespace RoboStand.Api;

public sealed record RegisterRequest(string Email, string Password);
public sealed record LoginRequest(string Email, string Password);
public sealed record AuthResponse(string Token, Guid UserId, string Role);
public sealed record UserResponse(Guid Id, string Email, string Role, DateTime CreatedAtUtc);
public sealed record StandResponse(Guid Id, string Name, bool IsActive);
public sealed record ReservationRequest(Guid StandId, DateTime StartUtc, DateTime EndUtc);
public sealed record ReservationResponse(Guid Id, Guid StandId, Guid UserId,
    DateTime StartUtc, DateTime EndUtc, string Status);
public sealed record ScheduleEntry(Guid ReservationId, DateTime StartUtc, DateTime EndUtc);
public sealed record ExerciseResponse(Guid Id, string Name, IReadOnlyList<string> Versions)
{
    public IReadOnlyList<ExerciseVersionResponse> VersionDetails { get; init; } = [];
}
public sealed record ExerciseVersionResponse(Guid Id, string Version, string ParameterSchemaJson);
public sealed record RunResponse(Guid Id, Guid ReservationId, Guid ExerciseVersionId,
    string Status, string? ResultJson, DateTime CreatedAtUtc);
public sealed record TelemetryResponse(Guid Id, long SequenceNumber, DateTime CapturedAtUtc,
    string Metric, decimal Value, string Unit);
