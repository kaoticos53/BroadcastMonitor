using Broadcast.Core;

namespace Broadcast.Contracts.Events;

public sealed record IntercomStateChangedEvent(
    string DeviceId,
    IntercomPanelState State,
    DateTimeOffset OccurredAt,
    IntercomPanelState? PreviousState = null) : IDomainEvent;
