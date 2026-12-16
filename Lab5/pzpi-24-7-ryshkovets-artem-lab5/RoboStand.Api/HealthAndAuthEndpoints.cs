using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using RoboStand.Core;
using RoboStand.Infrastructure;

namespace RoboStand.Api;

public static class HealthAndAuthEndpoints
{
    public static void MapHealthEndpoints(this WebApplication app)
    {
        app.MapGet("/health", () => Results.Ok(new { status = "ok" }))
            .WithTags("Health");
        app.MapGet("/health/db", async (RoboStandDbContext db, CancellationToken cancellationToken) =>
        {
            bool connected = await db.Database.CanConnectAsync(cancellationToken);
            return connected ? Results.Ok(new { status = "ok" })
                : Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }).WithTags("Health");
    }

    public static void MapAuthEndpoints(this WebApplication app)
    {
        var auth = app.MapGroup("/api/auth").WithTags("Auth");
        auth.MapPost("/register", RegisterAsync);
        auth.MapPost("/login", LoginAsync);

        app.MapGet("/api/users/me", async (HttpContext context, RoboStandDbContext db,
            CancellationToken cancellationToken) =>
        {
            Guid userId = context.User.UserId();
            AppUser? user = await db.Users.AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == userId, cancellationToken);
            return user is null ? Results.NotFound()
                : Results.Ok(new UserResponse(user.Id, user.Email, user.RoleName, user.CreatedAtUtc));
        }).RequireAuthorization().WithTags("Users");
    }

    private static async Task<IResult> RegisterAsync(RegisterRequest request,
        RoboStandDbContext db, IClock clock, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrEmpty(request.Password))
        {
            return Results.BadRequest(new { error = "Email and password are required." });
        }

        string email = request.Email.Trim().ToLowerInvariant();
        if (email.Length > 320 || !new EmailAddressAttribute().IsValid(email)
            || request.Password.Length < 12 || request.Password.Length > 128)
        {
            return Results.BadRequest(new { error = "Valid email and a 12–128 character password are required." });
        }

        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            Email = email,
            RoleName = RoleNames.Developer,
            CreatedAtUtc = clock.UtcNow
        };
        user.PasswordHash = new PasswordHasher<AppUser>().HashPassword(user, request.Password);
        db.Users.Add(user);
        db.QuotaSettings.Add(new QuotaSetting { UserId = user.Id });
        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            Action = "Registered",
            EntityType = "User",
            EntityId = user.Id,
            AtUtc = clock.UtcNow
        });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Results.Conflict(new { error = "Email already registered." });
        }

        return Results.Created($"/api/users/me", new UserResponse(user.Id, user.Email,
            user.RoleName, user.CreatedAtUtc));
    }

    private static async Task<IResult> LoginAsync(LoginRequest request,
        RoboStandDbContext db, JwtTokenService tokens, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrEmpty(request.Password))
        {
            return Results.Unauthorized();
        }

        string email = request.Email.Trim().ToLowerInvariant();
        AppUser? user = await db.Users.AsNoTracking()
            .FirstOrDefaultAsync(item => item.Email == email, cancellationToken);
        if (user is null || user.RoleName == RoleNames.Blocked || new PasswordHasher<AppUser>().VerifyHashedPassword(
                user, user.PasswordHash, request.Password) == PasswordVerificationResult.Failed)
        {
            return Results.Unauthorized();
        }

        return Results.Ok(new AuthResponse(tokens.CreateToken(user), user.Id, user.RoleName));
    }
}
