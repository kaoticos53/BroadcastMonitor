using Broadcast.Core;

namespace Broadcast.Contracts.Events;

public sealed record AlarmAcknowledgedEvent(
    string DeviceId,
    Alarm Alarm,
    DateTimeOffset OccurredAt) : IDomainEvent;
