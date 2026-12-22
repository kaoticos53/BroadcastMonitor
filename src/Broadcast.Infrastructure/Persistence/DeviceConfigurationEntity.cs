using Broadcast.Core;

namespace Broadcast.Infrastructure.Persistence;

public sealed class DeviceConfigurationEntity
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string DriverType { get; set; } = string.Empty;
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; }
    public bool Enabled { get; set; } = true;
    public string? ProfilePath { get; set; }
    public string? SettingsJson { get; set; }
    public string? BlueprintId { get; set; }

    public static DeviceConfigurationEntity FromDomain(DeviceConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        return new DeviceConfigurationEntity
        {
            Id = configuration.Id,
            Name = configuration.Name,
            DriverType = configuration.DriverType,
            Host = configuration.Host,
            Port = configuration.Port,
            Enabled = configuration.Enabled,
            ProfilePath = configuration.ProfilePath,
            SettingsJson = configuration.SettingsJson,
            BlueprintId = configuration.BlueprintId
        };
    }

    public void UpdateFromDomain(DeviceConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        Name = configuration.Name;
        DriverType = configuration.DriverType;
        Host = configuration.Host;
        Port = configuration.Port;
        Enabled = configuration.Enabled;
        ProfilePath = configuration.ProfilePath;
        SettingsJson = configuration.SettingsJson;
        BlueprintId = configuration.BlueprintId;
    }

    public DeviceConfiguration ToDomain() => new(
        Id: Id,
        Name: Name,
        DriverType: DriverType,
        Host: Host,
        Port: Port,
        Enabled: Enabled,
        ProfilePath: ProfilePath,
        SettingsJson: SettingsJson,
        BlueprintId: BlueprintId);
}
