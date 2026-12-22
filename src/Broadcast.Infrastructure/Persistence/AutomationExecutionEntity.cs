namespace Broadcast.Infrastructure.Persistence;

public sealed class AutomationExecutionEntity
{
    public long Id { get; set; }
    public string RuleId { get; set; } = string.Empty;
    public string RuleName { get; set; } = string.Empty;
    public string SourceDeviceId { get; set; } = string.Empty;
    public string TriggerSummary { get; set; } = string.Empty;
    public bool DryRun { get; set; }
    public bool AllSucceeded { get; set; }
    public string ActionResultsJson { get; set; } = "[]";
    public DateTimeOffset ExecutedAt { get; set; }
}
