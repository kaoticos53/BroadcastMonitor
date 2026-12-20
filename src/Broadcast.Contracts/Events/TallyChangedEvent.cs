using Broadcast.Core;

namespace Broadcast.Contracts.Events;

public sealed record TallyChangedEvent(
    string DeviceId,
    UmdUpdate Update,
    DateTimeOffset OccurredAt,
    UmdUpdate? PreviousUpdate = null) : IDomainEvent;
