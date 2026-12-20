using Broadcast.Core;

namespace Broadcast.Contracts.Events;

public sealed record AlarmRaisedEvent(
    string DeviceId,
    Alarm Alarm,
    DateTimeOffset OccurredAt) : IDomainEvent;
