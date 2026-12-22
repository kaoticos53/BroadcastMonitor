namespace Broadcast.Infrastructure.Persistence;

public sealed class RouterSnapshotEntity
{
    public string Id { get; set; } = string.Empty;
    public string DeviceId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string PortsJson { get; set; } = "[]";
    public string CrosspointsJson { get; set; } = "[]";
    public string? ConfigurationJson { get; set; }
    public DateTimeOffset CapturedAt { get; set; }
}
