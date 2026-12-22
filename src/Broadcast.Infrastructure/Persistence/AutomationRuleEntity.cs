namespace Broadcast.Infrastructure.Persistence;

public sealed class AutomationRuleEntity
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool Enabled { get; set; }
    public string SourceDeviceId { get; set; } = string.Empty;
    public int TriggerKind { get; set; }
    public string? AlarmCode { get; set; }
    public string? ParameterId { get; set; }
    public int? ComparisonOperator { get; set; }
    public double? ThresholdValue { get; set; }
    public int? PortIndex { get; set; }
    public int HoldOffSeconds { get; set; }
    public int CooldownSeconds { get; set; }
    public string ActionsJson { get; set; } = "[]";
    public DateTimeOffset UpdatedAt { get; set; }
}
