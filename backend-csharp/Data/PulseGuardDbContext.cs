using Microsoft.EntityFrameworkCore;
using PulseGuard.Data.Entities;
using Monitor = PulseGuard.Data.Entities.Monitor;

namespace PulseGuard.Data;

public class PulseGuardDbContext(DbContextOptions<PulseGuardDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();

    public DbSet<Monitor> Monitors => Set<Monitor>();

    public DbSet<PingLog> PingLogs => Set<PingLog>();

    public DbSet<Incident> Incidents => Set<Incident>();

    public DbSet<AlertSettings> AlertSettings => Set<AlertSettings>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<User>(entity =>
        {
            entity.ToTable("Users");
            entity.HasKey(u => u.Id);
            entity.Property(u => u.Email).HasMaxLength(320).IsRequired();
            entity.HasIndex(u => u.Email).IsUnique();
            entity.Property(u => u.PasswordHash).HasMaxLength(512).IsRequired();
            entity.Property(u => u.Plan).HasConversion<string>().HasMaxLength(16).IsRequired();
            entity.Property(u => u.CreatedAt).IsRequired();
        });

        modelBuilder.Entity<Monitor>(entity =>
        {
            entity.ToTable("Monitors");
            entity.HasKey(m => m.Id);
            entity.Property(m => m.Name).HasMaxLength(120).IsRequired();
            entity.Property(m => m.Url).HasMaxLength(2048).IsRequired();
            entity.Property(m => m.IntervalSeconds).IsRequired();
            entity.Property(m => m.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
            entity.Property(m => m.IsPublic).IsRequired();
            entity.Property(m => m.CreatedAt).IsRequired();
            entity.HasIndex(m => m.UserId);
            entity.HasOne(m => m.User)
                .WithMany(u => u.Monitors)
                .HasForeignKey(m => m.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PingLog>(entity =>
        {
            entity.ToTable("PingLogs");
            entity.HasKey(p => p.Id);
            entity.Property(p => p.Id).UseIdentityByDefaultColumn();
            entity.Property(p => p.Timestamp).IsRequired();
            entity.Property(p => p.LatencyMs).IsRequired();
            entity.Property(p => p.Success).IsRequired();
            entity.Property(p => p.Error).HasMaxLength(500);
            entity.Property(p => p.DnsMs);
            entity.Property(p => p.IcmpReachable);
            entity.Property(p => p.CertificateExpiresAt);

            // Hot path: recent results for one monitor, oldest first.
            entity.HasIndex(p => new { p.MonitorId, p.Timestamp })
                .HasDatabaseName("IX_PingLogs_MonitorId_Timestamp");

            entity.HasOne(p => p.Monitor)
                .WithMany(m => m.PingLogs)
                .HasForeignKey(p => p.MonitorId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Incident>(entity =>
        {
            entity.ToTable("Incidents");
            entity.HasKey(i => i.Id);
            entity.Property(i => i.StartedAt).IsRequired();
            entity.Property(i => i.Reason).HasMaxLength(500).IsRequired();
            entity.HasIndex(i => i.MonitorId);
            entity.HasOne(i => i.Monitor)
                .WithMany(m => m.Incidents)
                .HasForeignKey(i => i.MonitorId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AlertSettings>(entity =>
        {
            entity.ToTable("AlertSettings");
            entity.HasKey(a => a.UserId);
            entity.Property(a => a.EmailEnabled).IsRequired();
            entity.Property(a => a.DiscordWebhookUrl).HasMaxLength(2048);
            entity.Property(a => a.SlackWebhookUrl).HasMaxLength(2048);
            entity.Property(a => a.UpdatedAt).IsRequired();
            entity.HasOne(a => a.User)
                .WithOne(u => u.AlertSettings)
                .HasForeignKey<AlertSettings>(a => a.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
