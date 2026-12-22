namespace Broadcast.Core;

public sealed record DeviceConfiguration(
    string Id,
    string Name,
    string DriverType,
    string Host,
    int Port,
    bool Enabled = true,
    string? ProfilePath = null,
    string? SettingsJson = null,
    string? BlueprintId = null);
