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
    public DeviceOperationMode Mode { get; set; } = DeviceOperationMode.Real;
    public string? SimulatedHost { get; set; }
    public int? SimulatedPort { get; set; }
    public string? SimulatorSettingsJson { get; set; }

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
            BlueprintId = configuration.BlueprintId,
            Mode = configuration.Mode,
            SimulatedHost = configuration.SimulatedHost,
            SimulatedPort = configuration.SimulatedPort,
            SimulatorSettingsJson = configuration.SimulatorSettingsJson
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
        Mode = configuration.Mode;
        SimulatedHost = configuration.SimulatedHost;
        SimulatedPort = configuration.SimulatedPort;
        SimulatorSettingsJson = configuration.SimulatorSettingsJson;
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
        BlueprintId: BlueprintId,
        Mode: Mode,
        SimulatedHost: SimulatedHost,
        SimulatedPort: SimulatedPort,
        SimulatorSettingsJson: SimulatorSettingsJson);
}
