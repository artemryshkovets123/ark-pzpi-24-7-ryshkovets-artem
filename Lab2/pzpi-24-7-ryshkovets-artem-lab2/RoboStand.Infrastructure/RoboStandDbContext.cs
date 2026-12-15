using Microsoft.EntityFrameworkCore;
using RoboStand.Core;

namespace RoboStand.Infrastructure;

public sealed class RoboStandDbContext(DbContextOptions<RoboStandDbContext> options) : DbContext(options)
{
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<Stand> Stands => Set<Stand>();
    public DbSet<Reservation> Reservations => Set<Reservation>();
    public DbSet<Exercise> Exercises => Set<Exercise>();
    public DbSet<ExerciseVersion> ExerciseVersions => Set<ExerciseVersion>();
    public DbSet<ExerciseRun> ExerciseRuns => Set<ExerciseRun>();
    public DbSet<LocalConfirmation> LocalConfirmations => Set<LocalConfirmation>();
    public DbSet<IoTDevice> IoTDevices => Set<IoTDevice>();
    public DbSet<TelemetryEvent> TelemetryEvents => Set<TelemetryEvent>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();
    public DbSet<QuotaSetting> QuotaSettings => Set<QuotaSetting>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("btree_gist");

        modelBuilder.Entity<Role>(entity =>
        {
            entity.HasKey(role => role.Name);
            entity.Property(role => role.Name).HasMaxLength(32);
        });

        modelBuilder.Entity<AppUser>(entity =>
        {
            entity.HasKey(user => user.Id);
            entity.HasIndex(user => user.Email).IsUnique();
            entity.Property(user => user.Email).HasMaxLength(320);
            entity.Property(user => user.PasswordHash).HasMaxLength(512);
            entity.Property(user => user.RoleName).HasMaxLength(32);
            entity.HasOne(user => user.Role).WithMany().HasForeignKey(user => user.RoleName)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Stand>(entity =>
        {
            entity.HasKey(stand => stand.Id);
            entity.Property(stand => stand.Name).HasMaxLength(120);
        });

        modelBuilder.Entity<Reservation>(entity =>
        {
            entity.ToTable(table =>
            {
                table.HasCheckConstraint("CK_Reservations_Duration",
                    "\"EndUtc\" >= \"StartUtc\" + interval '1 minute' AND "
                    + "\"EndUtc\" <= \"StartUtc\" + interval '60 minutes'");
                table.HasCheckConstraint("CK_Reservations_Status",
                    "\"Status\" IN ('Active', 'Cancelled')");
            });
            entity.HasKey(reservation => reservation.Id);
            entity.HasIndex(reservation => new { reservation.StandId, reservation.StartUtc });
            entity.HasIndex(reservation => new { reservation.UserId, reservation.StartUtc });
            entity.Property(reservation => reservation.Status).HasMaxLength(16);
            entity.HasOne(reservation => reservation.User).WithMany()
                .HasForeignKey(reservation => reservation.UserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(reservation => reservation.Stand).WithMany()
                .HasForeignKey(reservation => reservation.StandId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Exercise>(entity =>
        {
            entity.HasKey(exercise => exercise.Id);
            entity.Property(exercise => exercise.Name).HasMaxLength(120);
            entity.HasMany(exercise => exercise.Versions).WithOne(version => version.Exercise)
                .HasForeignKey(version => version.ExerciseId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ExerciseVersion>(entity =>
        {
            entity.HasKey(version => version.Id);
            entity.HasIndex(version => new { version.ExerciseId, version.Version }).IsUnique();
            entity.Property(version => version.Version).HasMaxLength(32);
            entity.Property(version => version.ParameterSchemaJson).HasColumnType("jsonb");
        });

        modelBuilder.Entity<ExerciseRun>(entity =>
        {
            entity.HasKey(run => run.Id);
            entity.HasIndex(run => run.ReservationId);
            entity.Property(run => run.Status).HasMaxLength(32);
            entity.Property(run => run.ParametersJson).HasColumnType("jsonb");
            entity.Property(run => run.ResultJson).HasColumnType("jsonb");
            entity.HasOne(run => run.Reservation).WithMany()
                .HasForeignKey(run => run.ReservationId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(run => run.ExerciseVersion).WithMany()
                .HasForeignKey(run => run.ExerciseVersionId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<LocalConfirmation>(entity =>
        {
            entity.ToTable(table => table.HasCheckConstraint("CK_LocalConfirmations_Expiry",
                "\"ExpiresAtUtc\" > \"ConfirmedAtUtc\""));
            entity.HasKey(confirmation => confirmation.Id);
            entity.HasIndex(confirmation => confirmation.ExerciseRunId);
            entity.HasOne(confirmation => confirmation.ExerciseRun).WithMany()
                .HasForeignKey(confirmation => confirmation.ExerciseRunId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(confirmation => confirmation.OperatorUser).WithMany()
                .HasForeignKey(confirmation => confirmation.OperatorUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<IoTDevice>(entity =>
        {
            entity.HasKey(device => device.Id);
            entity.HasIndex(device => device.StandId);
            entity.Property(device => device.Name).HasMaxLength(120);
            entity.Property(device => device.KeyHash).HasMaxLength(64);
            entity.HasOne(device => device.Stand).WithMany()
                .HasForeignKey(device => device.StandId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<TelemetryEvent>(entity =>
        {
            entity.HasKey(item => item.Id);
            entity.HasIndex(item => new { item.ExerciseRunId, item.SequenceNumber }).IsUnique();
            entity.HasIndex(item => new { item.StandId, item.CapturedAtUtc });
            entity.Property(item => item.Metric).HasMaxLength(80);
            entity.Property(item => item.Unit).HasMaxLength(24);
            entity.Property(item => item.Value).HasPrecision(18, 4);
            entity.HasOne(item => item.ExerciseRun).WithMany()
                .HasForeignKey(item => item.ExerciseRunId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(item => item.Stand).WithMany()
                .HasForeignKey(item => item.StandId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(item => item.IoTDevice).WithMany()
                .HasForeignKey(item => item.IoTDeviceId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AuditEvent>(entity =>
        {
            entity.HasKey(item => item.Id);
            entity.HasIndex(item => item.AtUtc);
            entity.Property(item => item.Action).HasMaxLength(80);
            entity.Property(item => item.EntityType).HasMaxLength(80);
            entity.Property(item => item.DetailsJson).HasColumnType("jsonb");
            entity.HasOne(item => item.User).WithMany()
                .HasForeignKey(item => item.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<QuotaSetting>(entity =>
        {
            entity.ToTable(table => table.HasCheckConstraint("CK_QuotaSettings_Minutes",
                "\"DailyMinutes\" > 0"));
            entity.HasKey(setting => setting.UserId);
            entity.HasOne(setting => setting.User).WithOne()
                .HasForeignKey<QuotaSetting>(setting => setting.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
