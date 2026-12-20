using Broadcast.Core;

namespace Broadcast.Contracts.Events;

public sealed record CrosspointChangedEvent(
    string DeviceId,
    Crosspoint Crosspoint,
    DateTimeOffset OccurredAt,
    Crosspoint? PreviousCrosspoint = null) : IDomainEvent;
