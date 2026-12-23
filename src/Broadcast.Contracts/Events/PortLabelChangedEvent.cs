using Broadcast.Core;

namespace Broadcast.Contracts.Events;

public sealed record PortLabelChangedEvent(
    string DeviceId,
    PortLabelConfig? Config,
    DateTimeOffset OccurredAt,
    string? DeletedKey = null) : IDomainEvent;
