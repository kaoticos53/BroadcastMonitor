using System.Text.Json;
using Broadcast.Core;

namespace Broadcast.Infrastructure.Persistence;

public sealed class DeviceEntity
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string DeviceType { get; set; } = string.Empty;
    public string Protocol { get; set; } = string.Empty;
    public string Endpoint { get; set; } = string.Empty;
    public ConnectionState ConnectionState { get; set; } = ConnectionState.Disconnected;
    public string? ProfileName { get; set; }
    public string? MetadataJson { get; set; }

    public static DeviceEntity FromDomain(Device device)
    {
        ArgumentNullException.ThrowIfNull(device);

        return new DeviceEntity
        {
            Id = device.Id,
            Name = device.Name,
            DeviceType = device.DeviceType,
            Protocol = device.Protocol,
            Endpoint = device.Endpoint,
            ConnectionState = device.ConnectionState,
            ProfileName = device.ProfileName,
            MetadataJson = device.Metadata is { Count: > 0 }
                ? JsonSerializer.Serialize(device.Metadata)
                : null
        };
    }

    public void UpdateFromDomain(Device device)
    {
        ArgumentNullException.ThrowIfNull(device);

        Name = device.Name;
        DeviceType = device.DeviceType;
        Protocol = device.Protocol;
        Endpoint = device.Endpoint;
        ConnectionState = device.ConnectionState;
        ProfileName = device.ProfileName;
        MetadataJson = device.Metadata is { Count: > 0 }
            ? JsonSerializer.Serialize(device.Metadata)
            : null;
    }

    public Device ToDomain()
    {
        IReadOnlyDictionary<string, string>? metadata = null;
        if (!string.IsNullOrWhiteSpace(MetadataJson))
        {
            metadata = JsonSerializer.Deserialize<Dictionary<string, string>>(MetadataJson);
        }

        return new Device(
            Id: Id,
            Name: Name,
            DeviceType: DeviceType,
            Protocol: Protocol,
            Endpoint: Endpoint,
            ConnectionState: ConnectionState,
            ProfileName: ProfileName,
            Metadata: metadata);
    }
}
