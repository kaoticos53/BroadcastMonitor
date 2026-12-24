using Broadcast.Core;

namespace Broadcast.Infrastructure.Persistence;

public sealed class CustomPanelEntity
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public PanelScope Scope { get; set; }
    public PanelLayoutMode LayoutMode { get; set; }
    public string? DeviceId { get; set; }
    public string? BlueprintId { get; set; }
    public bool IsTemplate { get; set; }
    public int ViewOrder { get; set; }
    public string? Description { get; set; }
    public string WidgetsJson { get; set; } = "[]";
    public DateTimeOffset UpdatedAt { get; set; }
}
