namespace Broadcast.Core;

public sealed record Device(
    string Id,
    string Name,
    string DeviceType,
    string Protocol,
    string Endpoint,
    ConnectionState ConnectionState = ConnectionState.Disconnected,
    string? ProfileName = null,
    IReadOnlyDictionary<string, string>? Metadata = null);
