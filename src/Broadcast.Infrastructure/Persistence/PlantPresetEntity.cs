namespace Broadcast.Infrastructure.Persistence;

public sealed class PlantPresetEntity
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string BundleJson { get; set; } = "{}";
    public DateTimeOffset UpdatedAt { get; set; }
}
