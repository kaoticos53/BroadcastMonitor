using Broadcast.Core;

namespace Broadcast.Contracts.Events;

public sealed record RouterInventoryChangedEvent(
    string DeviceId,
    IReadOnlyList<RouterPort> Ports,
    DateTimeOffset OccurredAt) : IDomainEvent;
