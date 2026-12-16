using Microsoft.EntityFrameworkCore;
using Npgsql;
using RoboStand.Core;
using RoboStand.Infrastructure;

namespace RoboStand.Api;

public static class StandAndReservationEndpoints
{
    public static void MapStandAndReservationEndpoints(this WebApplication app)
    {
        app.MapGet("/api/stands", async (RoboStandDbContext db, CancellationToken cancellationToken) =>
        {
            StandResponse[] stands = await db.Stands.AsNoTracking()
                .OrderBy(stand => stand.Name)
                .Select(stand => new StandResponse(stand.Id, stand.Name, stand.IsActive))
                .ToArrayAsync(cancellationToken);
            return Results.Ok(stands);
        }).WithTags("Stands");

        app.MapGet("/api/stands/{standId:guid}/schedule", GetScheduleAsync)
            .WithTags("Stands");

        var reservations = app.MapGroup("/api/reservations")
            .RequireAuthorization().WithTags("Reservations");
        reservations.MapPost("/", CreateReservationAsync);
        reservations.MapGet("/", ListReservationsAsync);
        reservations.MapGet("/{id:guid}", GetReservationAsync);
        reservations.MapDelete("/{id:guid}", CancelReservationAsync);
    }

    private static async Task<IResult> GetScheduleAsync(Guid standId, DateTime from,
        DateTime to, RoboStandDbContext db, CancellationToken cancellationToken)
    {
        if (from.Kind != DateTimeKind.Utc || to.Kind != DateTimeKind.Utc || from >= to)
        {
            return Results.BadRequest(new { error = "Use a valid UTC range." });
        }

        if (!await db.Stands.AnyAsync(stand => stand.Id == standId, cancellationToken))
        {
            return Results.NotFound();
        }

        ScheduleEntry[] entries = await db.Reservations.AsNoTracking()
            .Where(item => item.StandId == standId && item.Status == ReservationStatuses.Active
                && item.StartUtc < to && from < item.EndUtc)
            .OrderBy(item => item.StartUtc)
            .Select(item => new ScheduleEntry(item.Id, item.StartUtc, item.EndUtc))
            .ToArrayAsync(cancellationToken);
        return Results.Ok(entries);
    }

    private static async Task<IResult> CreateReservationAsync(ReservationRequest request,
        HttpContext context, RoboStandDbContext db, IClock clock,
        CancellationToken cancellationToken)
    {
        if (!BookingRules.IsValidInterval(request.StartUtc, request.EndUtc)
            || request.StartUtc <= clock.UtcNow || request.EndUtc.Date == DateTime.MaxValue.Date)
        {
            return Results.BadRequest(new { error = "Use a future UTC interval of 1–60 minutes." });
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await WriteGate.LockAsync(db, cancellationToken);
        Guid userId = context.User.UserId();
        int quota = await db.QuotaSettings.Where(item => item.UserId == userId)
            .Select(item => (int?)item.DailyMinutes).SingleOrDefaultAsync(cancellationToken) ?? 120;
        DateTime firstDay = request.StartUtc.Date;
        DateTime lastDay = request.EndUtc.AddTicks(-1).Date;
        DateTime rangeEnd = lastDay.AddDays(1);
        Reservation[] existing = await db.Reservations.AsNoTracking()
            .Where(item => item.UserId == userId && item.Status == ReservationStatuses.Active
                && item.StartUtc < rangeEnd && firstDay < item.EndUtc)
            .ToArrayAsync(cancellationToken);
        if (!UsageRules.FitsDailyQuota(existing, request.StartUtc, request.EndUtc, quota))
        {
            return Results.Conflict(new { error = "Daily UTC quota exceeded." });
        }

        if (!await db.Stands.AnyAsync(stand => stand.Id == request.StandId && stand.IsActive,
            cancellationToken))
        {
            return Results.NotFound(new { error = "Active stand not found." });
        }

        var reservation = new Reservation
        {
            Id = Guid.NewGuid(),
            UserId = context.User.UserId(),
            StandId = request.StandId,
            StartUtc = request.StartUtc,
            EndUtc = request.EndUtc,
            Status = ReservationStatuses.Active,
            CreatedAtUtc = clock.UtcNow
        };
        db.Reservations.Add(reservation);
        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid(),
            UserId = reservation.UserId,
            Action = "ReservationCreated",
            EntityType = "Reservation",
            EntityId = reservation.Id,
            AtUtc = clock.UtcNow
        });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        { SqlState: "23P01" })
        {
            return Results.Conflict(new { error = "Stand is already reserved for this interval." });
        }

        await transaction.CommitAsync(cancellationToken);
        return Results.Created($"/api/reservations/{reservation.Id}", ToResponse(reservation));
    }

    private static async Task<IResult> ListReservationsAsync(HttpContext context,
        RoboStandDbContext db, CancellationToken cancellationToken)
    {
        Guid userId = context.User.UserId();
        ReservationResponse[] items = await db.Reservations.AsNoTracking()
            .Where(item => item.UserId == userId)
            .OrderByDescending(item => item.StartUtc)
            .Select(item => new ReservationResponse(item.Id, item.StandId, item.UserId,
                item.StartUtc, item.EndUtc, item.Status))
            .ToArrayAsync(cancellationToken);
        return Results.Ok(items);
    }

    private static async Task<IResult> GetReservationAsync(Guid id, HttpContext context,
        RoboStandDbContext db, CancellationToken cancellationToken)
    {
        Guid userId = context.User.UserId();
        Reservation? item = await db.Reservations.AsNoTracking()
            .FirstOrDefaultAsync(reservation => reservation.Id == id && reservation.UserId == userId,
                cancellationToken);
        return item is null ? Results.NotFound() : Results.Ok(ToResponse(item));
    }

    private static async Task<IResult> CancelReservationAsync(Guid id, HttpContext context,
        RoboStandDbContext db, IClock clock, CancellationToken cancellationToken)
    {
        Guid userId = context.User.UserId();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await WriteGate.LockAsync(db, cancellationToken);
        Reservation? item = await db.Reservations
            .FirstOrDefaultAsync(reservation => reservation.Id == id && reservation.UserId == userId,
                cancellationToken);
        if (item is null)
        {
            return Results.NotFound();
        }

        if (item.Status != ReservationStatuses.Active || item.StartUtc <= clock.UtcNow)
        {
            return Results.Conflict(new { error = "Only future active reservations can be cancelled." });
        }

        item.Status = ReservationStatuses.Cancelled;
        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Action = "ReservationCancelled",
            EntityType = "Reservation",
            EntityId = item.Id,
            AtUtc = clock.UtcNow
        });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Results.NoContent();
    }

    private static ReservationResponse ToResponse(Reservation item)
    {
        return new ReservationResponse(item.Id, item.StandId, item.UserId,
            item.StartUtc, item.EndUtc, item.Status);
    }
}
