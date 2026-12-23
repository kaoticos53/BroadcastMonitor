using Broadcast.Core;

namespace Broadcast.Infrastructure.Persistence;

public sealed class PortLabelEntity
{
    public string Id { get; set; } = string.Empty;
    public string DeviceId { get; set; } = string.Empty;
    public RouterPortDirection Direction { get; set; }
    public string Level { get; set; } = "Video";
    public int PortIndex { get; set; }
    public string? FixedLabel { get; set; }
    public PortLabelMode Mode { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
