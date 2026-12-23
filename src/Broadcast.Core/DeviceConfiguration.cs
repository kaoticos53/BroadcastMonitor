namespace Broadcast.Core;

public enum DeviceOperationMode
{
    Real = 0,
    Simulated = 1
}

public sealed record DeviceConfiguration(
    string Id,
    string Name,
    string DriverType,
    string Host,
    int Port,
    bool Enabled = true,
    string? ProfilePath = null,
    string? SettingsJson = null,
    string? BlueprintId = null,
    DeviceOperationMode Mode = DeviceOperationMode.Real,
    string? SimulatedHost = null,
    int? SimulatedPort = null,
    string? SimulatorSettingsJson = null);
