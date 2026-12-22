using Broadcast.Core;

namespace Broadcast.Contracts.Events;

public sealed record AutomationRuleTriggeredEvent(
    string DeviceId,
    AutomationExecutionRecord Execution,
    DateTimeOffset OccurredAt) : IDomainEvent;
