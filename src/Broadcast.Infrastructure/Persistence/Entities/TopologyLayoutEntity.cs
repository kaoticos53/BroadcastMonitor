namespace Broadcast.Infrastructure.Persistence;

public sealed class TopologyLayoutEntity
{
    public const string DefaultId = "default";

    public string Id { get; set; } = DefaultId;
    public string LayoutJson { get; set; } = "{}";
    public DateTimeOffset UpdatedAt { get; set; }
}
