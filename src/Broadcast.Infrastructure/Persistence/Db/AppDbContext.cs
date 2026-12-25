using Broadcast.Core;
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
    public DbSet<TelemetrySampleEntity> TelemetrySamples => Set<TelemetrySampleEntity>();
    public DbSet<AlarmHistoryEntity> AlarmHistory => Set<AlarmHistoryEntity>();
    public DbSet<TopologyLayoutEntity> TopologyLayouts => Set<TopologyLayoutEntity>();
    public DbSet<SalvoEntity> Salvos => Set<SalvoEntity>();
    public DbSet<AuditLogEntity> AuditLogs => Set<AuditLogEntity>();
    public DbSet<AutomationRuleEntity> AutomationRules => Set<AutomationRuleEntity>();
    public DbSet<AutomationExecutionEntity> AutomationExecutions => Set<AutomationExecutionEntity>();
    public DbSet<RouterSnapshotEntity> RouterSnapshots => Set<RouterSnapshotEntity>();
    public DbSet<NotificationChannelEntity> NotificationChannels => Set<NotificationChannelEntity>();
    public DbSet<PortLabelEntity> PortLabels => Set<PortLabelEntity>();
    public DbSet<PlantPresetEntity> PlantPresets => Set<PlantPresetEntity>();
    public DbSet<CustomPanelEntity> CustomPanels => Set<CustomPanelEntity>();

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
            entity.Property(e => e.BlueprintId).HasMaxLength(128);
            entity.Property(e => e.Mode).HasConversion<int>().HasDefaultValue(DeviceOperationMode.Real).IsRequired();
            entity.Property(e => e.SimulatedHost).HasMaxLength(256);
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

        modelBuilder.Entity<TelemetrySampleEntity>(entity =>
        {
            entity.ToTable("TelemetrySamples");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedOnAdd();
            entity.Property(e => e.DeviceId).HasMaxLength(128).IsRequired();
            entity.Property(e => e.ParameterId).HasMaxLength(128).IsRequired();
            entity.Property(e => e.NumericValue).IsRequired();
            entity.Property(e => e.Timestamp).HasConversion(dateTimeOffsetConverter).IsRequired();

            entity.HasIndex(e => new { e.DeviceId, e.ParameterId, e.Timestamp });
            entity.HasIndex(e => e.Timestamp);
        });

        modelBuilder.Entity<AlarmHistoryEntity>(entity =>
        {
            entity.ToTable("AlarmHistory");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedOnAdd();
            entity.Property(e => e.AlarmId).HasMaxLength(256).IsRequired();
            entity.Property(e => e.DeviceId).HasMaxLength(128).IsRequired();
            entity.Property(e => e.Severity).HasConversion<int>().IsRequired();
            entity.Property(e => e.State).HasConversion<int>().IsRequired();
            entity.Property(e => e.Message).HasMaxLength(1024).IsRequired();
            entity.Property(e => e.RaisedAt).HasConversion(dateTimeOffsetConverter).IsRequired();
            entity.Property(e => e.AckedAt).HasConversion(dateTimeOffsetConverter);
            entity.Property(e => e.ClearedAt).HasConversion(dateTimeOffsetConverter);

            entity.HasIndex(e => new { e.DeviceId, e.RaisedAt });
            entity.HasIndex(e => e.RaisedAt);
            entity.HasIndex(e => e.AlarmId);
        });

        modelBuilder.Entity<TopologyLayoutEntity>(entity =>
        {
            entity.ToTable("TopologyLayouts");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasMaxLength(64).IsRequired();
            entity.Property(e => e.LayoutJson).IsRequired();
            entity.Property(e => e.UpdatedAt).HasConversion(dateTimeOffsetConverter).IsRequired();
        });

        modelBuilder.Entity<SalvoEntity>(entity =>
        {
            entity.ToTable("Salvos");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasMaxLength(128).IsRequired();
            entity.Property(e => e.Name).HasMaxLength(256).IsRequired();
            entity.Property(e => e.Description).HasMaxLength(1024);
            entity.Property(e => e.EntriesJson).IsRequired();
            entity.Property(e => e.UpdatedAt).HasConversion(dateTimeOffsetConverter).IsRequired();
        });

        modelBuilder.Entity<AuditLogEntity>(entity =>
        {
            entity.ToTable("AuditLogs");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedOnAdd();
            entity.Property(e => e.Timestamp).HasConversion(dateTimeOffsetConverter).IsRequired();
            entity.Property(e => e.Actor).HasMaxLength(128).IsRequired();
            entity.Property(e => e.Role).HasMaxLength(64).IsRequired();
            entity.Property(e => e.Action).HasMaxLength(128).IsRequired();
            entity.Property(e => e.TargetId).HasMaxLength(256).IsRequired();
            entity.Property(e => e.Details).HasMaxLength(1024);
            entity.Property(e => e.Succeeded).IsRequired();

            entity.HasIndex(e => e.Timestamp);
            entity.HasIndex(e => e.Action);
        });

        modelBuilder.Entity<AutomationRuleEntity>(entity =>
        {
            entity.ToTable("AutomationRules");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasMaxLength(128).IsRequired();
            entity.Property(e => e.Name).HasMaxLength(256).IsRequired();
            entity.Property(e => e.Enabled).IsRequired();
            entity.Property(e => e.SourceDeviceId).HasMaxLength(128).IsRequired();
            entity.Property(e => e.TriggerKind).IsRequired();
            entity.Property(e => e.AlarmCode).HasMaxLength(128);
            entity.Property(e => e.ParameterId).HasMaxLength(128);
            entity.Property(e => e.ActionsJson).IsRequired();
            entity.Property(e => e.UpdatedAt).HasConversion(dateTimeOffsetConverter).IsRequired();

            entity.HasIndex(e => e.SourceDeviceId);
        });

        modelBuilder.Entity<AutomationExecutionEntity>(entity =>
        {
            entity.ToTable("AutomationExecutions");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedOnAdd();
            entity.Property(e => e.RuleId).HasMaxLength(128).IsRequired();
            entity.Property(e => e.RuleName).HasMaxLength(256).IsRequired();
            entity.Property(e => e.SourceDeviceId).HasMaxLength(128).IsRequired();
            entity.Property(e => e.TriggerSummary).HasMaxLength(512).IsRequired();
            entity.Property(e => e.ActionResultsJson).IsRequired();
            entity.Property(e => e.ExecutedAt).HasConversion(dateTimeOffsetConverter).IsRequired();

            entity.HasIndex(e => e.RuleId);
            entity.HasIndex(e => e.ExecutedAt);
        });

        modelBuilder.Entity<RouterSnapshotEntity>(entity =>
        {
            entity.ToTable("RouterSnapshots");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasMaxLength(128).IsRequired();
            entity.Property(e => e.DeviceId).HasMaxLength(128).IsRequired();
            entity.Property(e => e.Name).HasMaxLength(256).IsRequired();
            entity.Property(e => e.Description).HasMaxLength(1024);
            entity.Property(e => e.PortsJson).IsRequired();
            entity.Property(e => e.CrosspointsJson).IsRequired();
            entity.Property(e => e.CapturedAt).HasConversion(dateTimeOffsetConverter).IsRequired();

            entity.HasIndex(e => e.DeviceId);
        });

        modelBuilder.Entity<NotificationChannelEntity>(entity =>
        {
            entity.ToTable("NotificationChannels");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasMaxLength(128).IsRequired();
            entity.Property(e => e.Name).HasMaxLength(256).IsRequired();
            entity.Property(e => e.Kind).IsRequired();
            entity.Property(e => e.TargetUrlOrHost).HasMaxLength(2048).IsRequired();
            entity.Property(e => e.MinSeverity).IsRequired();
            entity.Property(e => e.SuppressDownstream).IsRequired();
            entity.Property(e => e.CooldownSeconds).IsRequired();
            entity.Property(e => e.Enabled).IsRequired();
            entity.Property(e => e.UpdatedAt).HasConversion(dateTimeOffsetConverter).IsRequired();
        });

        modelBuilder.Entity<PortLabelEntity>(entity =>
        {
            entity.ToTable("PortLabels");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasMaxLength(256).IsRequired();
            entity.Property(e => e.DeviceId).HasMaxLength(128).IsRequired();
            entity.Property(e => e.Direction).HasConversion<int>().IsRequired();
            entity.Property(e => e.Level).HasMaxLength(64).IsRequired();
            entity.Property(e => e.PortIndex).IsRequired();
            entity.Property(e => e.FixedLabel).HasMaxLength(256);
            entity.Property(e => e.Mode).HasConversion<int>().IsRequired();
            entity.Property(e => e.UpdatedAt).HasConversion(dateTimeOffsetConverter).IsRequired();

            entity.HasIndex(e => e.DeviceId);
        });

        modelBuilder.Entity<PlantPresetEntity>(entity =>
        {
            entity.ToTable("PlantPresets");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasMaxLength(64).IsRequired();
            entity.Property(e => e.Name).HasMaxLength(256).IsRequired();
            entity.Property(e => e.Description).HasMaxLength(1024);
            entity.Property(e => e.BundleJson).IsRequired();
            entity.Property(e => e.UpdatedAt).HasConversion(dateTimeOffsetConverter).IsRequired();
        });

        modelBuilder.Entity<CustomPanelEntity>(entity =>
        {
            entity.ToTable("CustomPanels");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasMaxLength(128).IsRequired();
            entity.Property(e => e.Name).HasMaxLength(256).IsRequired();
            entity.Property(e => e.Scope).HasConversion<int>().IsRequired();
            entity.Property(e => e.LayoutMode).HasConversion<int>().IsRequired();
            entity.Property(e => e.DeviceId).HasMaxLength(128);
            entity.Property(e => e.BlueprintId).HasMaxLength(128);
            entity.Property(e => e.IsTemplate).IsRequired();
            entity.Property(e => e.ViewOrder).IsRequired();
            entity.Property(e => e.Description).HasMaxLength(1024);
            entity.Property(e => e.WidgetsJson).IsRequired();
            entity.Property(e => e.UpdatedAt).HasConversion(dateTimeOffsetConverter).IsRequired();

            entity.HasIndex(e => e.DeviceId);
        });
    }
}
