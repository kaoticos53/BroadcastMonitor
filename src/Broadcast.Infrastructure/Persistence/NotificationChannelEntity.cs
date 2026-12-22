namespace Broadcast.Infrastructure.Persistence;

public sealed class NotificationChannelEntity
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int Kind { get; set; }
    public string TargetUrlOrHost { get; set; } = string.Empty;
    public int? Port { get; set; }
    public int MinSeverity { get; set; }
    public bool SuppressDownstream { get; set; }
    public int CooldownSeconds { get; set; }
    public bool Enabled { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
