using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using RoboStand.Api;
using RoboStand.Core;
using RoboStand.Infrastructure;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddConsole();

builder.Services.AddDbContext<RoboStandDbContext>((services, options) =>
{
    string connectionString = services.GetRequiredService<IConfiguration>()
        .GetConnectionString("RoboStand")
        ?? throw new InvalidOperationException("Set ConnectionStrings__RoboStand.");
    options.UseNpgsql(connectionString);
});
builder.Services.AddSingleton<IClock, SystemClock>();
builder.Services.AddScoped<JwtTokenService>();
builder.Services.AddHostedService<RunExpiryWorker>();
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        string jwtKey = builder.Configuration["Jwt:Key"]
            ?? throw new InvalidOperationException("Set Jwt__Key.");
        if (Encoding.UTF8.GetByteCount(jwtKey) < 32)
        {
            throw new InvalidOperationException("Jwt__Key must contain at least 32 UTF-8 bytes.");
        }

        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                var db = context.HttpContext.RequestServices.GetRequiredService<RoboStandDbContext>();
                if (!Guid.TryParse(context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier), out Guid id))
                {
                    context.Fail("Invalid identity.");
                    return;
                }

                string? role = await db.Users.AsNoTracking().Where(user => user.Id == id)
                    .Select(user => user.RoleName).FirstOrDefaultAsync(context.HttpContext.RequestAborted);
                if (role is null || role == RoleNames.Blocked || !context.Principal!.IsInRole(role))
                {
                    context.Fail("Account or role changed. Sign in again.");
                }
            }
        };
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"] ?? "RoboStand.Local",
            ValidateAudience = true,
            ValidAudience = builder.Configuration["Jwt:Audience"] ?? "RoboStand.Local",
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30)
        };
    });
builder.Services.AddAuthorization();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

using (IServiceScope scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<RoboStandDbContext>();
    await db.Database.MigrateAsync();
    await DatabaseSetup.SeedAsync(db, CancellationToken.None);
}

app.UseDefaultFiles();
app.UseStaticFiles();
app.UseSwagger();
app.UseSwaggerUI();
app.UseAuthentication();
app.UseAuthorization();
app.MapRoboStandEndpoints();

app.Run();

public partial class Program;
