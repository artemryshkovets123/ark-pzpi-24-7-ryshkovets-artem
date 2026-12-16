namespace RoboStand.Core;

public static class RoleNames
{
    public const string Developer = "Developer";
    public const string Operator = "Operator";
    public const string Administrator = "Administrator";
    public const string Blocked = "Blocked";
}

public static class ReservationStatuses
{
    public const string Active = "Active";
    public const string Cancelled = "Cancelled";
}

public sealed class Role
{
    public string Name { get; set; } = string.Empty;
}

public sealed class AppUser
{
    public Guid Id { get; set; }
    public string Email { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string RoleName { get; set; } = RoleNames.Developer;
    public Role? Role { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class Stand
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
}

public sealed class Reservation
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public AppUser? User { get; set; }
    public Guid StandId { get; set; }
    public Stand? Stand { get; set; }
    public DateTime StartUtc { get; set; }
    public DateTime EndUtc { get; set; }
    public string Status { get; set; } = ReservationStatuses.Active;
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class Exercise
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsAllowed { get; set; }
    public List<ExerciseVersion> Versions { get; set; } = [];
}

public sealed class ExerciseVersion
{
    public Guid Id { get; set; }
    public Guid ExerciseId { get; set; }
    public Exercise? Exercise { get; set; }
    public string Version { get; set; } = string.Empty;
    public string ParameterSchemaJson { get; set; } = "{}";
}

public sealed class ExerciseRun
{
    public Guid Id { get; set; }
    public Guid ReservationId { get; set; }
    public Reservation? Reservation { get; set; }
    public Guid ExerciseVersionId { get; set; }
    public ExerciseVersion? ExerciseVersion { get; set; }
    public string Status { get; set; } = "Pending";
    public string ParametersJson { get; set; } = "{}";
    public string? ResultJson { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? EndedAtUtc { get; set; }
}

public sealed class LocalConfirmation
{
    public Guid Id { get; set; }
    public Guid ExerciseRunId { get; set; }
    public ExerciseRun? ExerciseRun { get; set; }
    public Guid OperatorUserId { get; set; }
    public AppUser? OperatorUser { get; set; }
    public DateTime ConfirmedAtUtc { get; set; }
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime? UsedAtUtc { get; set; }
}

public sealed class IoTDevice
{
    public Guid Id { get; set; }
    public Guid StandId { get; set; }
    public Stand? Stand { get; set; }
    public string Name { get; set; } = string.Empty;
    public string KeyHash { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class TelemetryEvent
{
    public Guid Id { get; set; }
    public Guid ExerciseRunId { get; set; }
    public ExerciseRun? ExerciseRun { get; set; }
    public Guid StandId { get; set; }
    public Stand? Stand { get; set; }
    public Guid? IoTDeviceId { get; set; }
    public IoTDevice? IoTDevice { get; set; }
    public long SequenceNumber { get; set; }
    public DateTime CapturedAtUtc { get; set; }
    public string Metric { get; set; } = string.Empty;
    public decimal Value { get; set; }
    public string Unit { get; set; } = string.Empty;
}

public sealed class AuditEvent
{
    public Guid Id { get; set; }
    public Guid? UserId { get; set; }
    public AppUser? User { get; set; }
    public string Action { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public Guid? EntityId { get; set; }
    public DateTime AtUtc { get; set; }
    public string? DetailsJson { get; set; }
}

public sealed class QuotaSetting
{
    public Guid UserId { get; set; }
    public AppUser? User { get; set; }
    public int DailyMinutes { get; set; } = 120;
}
