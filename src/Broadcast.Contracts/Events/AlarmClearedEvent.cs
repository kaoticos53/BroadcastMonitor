using Broadcast.Core;

namespace Broadcast.Contracts.Events;

public sealed record AlarmClearedEvent(
    string DeviceId,
    Alarm Alarm,
    DateTimeOffset OccurredAt) : IDomainEvent;
