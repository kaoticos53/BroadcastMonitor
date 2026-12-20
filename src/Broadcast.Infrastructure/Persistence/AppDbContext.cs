using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Broadcast.Infrastructure.Persistence;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options)
        : base(options)
    {
    }

    protected AppDbContext(DbContextOptions options)
        : base(options)
    {
    }

    public DbSet<DeviceConfigurationEntity> DeviceConfigurations => Set<DeviceConfigurationEntity>();
    public DbSet<DeviceEntity> Devices => Set<DeviceEntity>();
    public DbSet<AlarmEntity> Alarms => Set<AlarmEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        var dateTimeOffsetConverter = new DateTimeOffsetToBinaryConverter();

        modelBuilder.Entity<DeviceConfigurationEntity>(entity =>
        {
            entity.ToTable("DeviceConfigurations");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasMaxLength(128).IsRequired();
            entity.Property(e => e.Name).HasMaxLength(256).IsRequired();
            entity.Property(e => e.DriverType).HasMaxLength(128).IsRequired();
            entity.Property(e => e.Host).HasMaxLength(256).IsRequired();
            entity.Property(e => e.Port).IsRequired();
            entity.Property(e => e.Enabled).IsRequired();
            entity.Property(e => e.ProfilePath).HasMaxLength(256);
            entity.HasIndex(e => e.Enabled);
        });

        modelBuilder.Entity<DeviceEntity>(entity =>
        {
            entity.ToTable("devices");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasMaxLength(128).IsRequired();
            entity.Property(e => e.Name).HasMaxLength(256).IsRequired();
            entity.Property(e => e.DeviceType).HasMaxLength(128).IsRequired();
            entity.Property(e => e.Protocol).HasMaxLength(64).IsRequired();
            entity.Property(e => e.Endpoint).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ProfileName).HasMaxLength(128);
            entity.Property(e => e.ConnectionState).HasConversion<int>().IsRequired();
        });

        modelBuilder.Entity<AlarmEntity>(entity =>
        {
            entity.ToTable("alarms");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasMaxLength(256).IsRequired();
            entity.Property(e => e.DeviceId).HasMaxLength(128).IsRequired();
            entity.Property(e => e.Code).HasMaxLength(128).IsRequired();
            entity.Property(e => e.Message).HasMaxLength(1024).IsRequired();
            entity.Property(e => e.AckedBy).HasMaxLength(128);
            entity.Property(e => e.Severity).HasConversion<int>().IsRequired();
            entity.Property(e => e.State).HasConversion<int>().IsRequired();
            entity.Property(e => e.RaisedAt).HasConversion(dateTimeOffsetConverter).IsRequired();
            entity.Property(e => e.AckedAt).HasConversion(dateTimeOffsetConverter);
            entity.Property(e => e.ClearedAt).HasConversion(dateTimeOffsetConverter);

            entity.HasIndex(e => new { e.DeviceId, e.State });
            entity.HasIndex(e => e.RaisedAt);
        });
    }
}
