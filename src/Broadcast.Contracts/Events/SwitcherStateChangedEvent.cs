using Broadcast.Core;

namespace Broadcast.Contracts.Events;

public sealed record SwitcherStateChangedEvent(
    string DeviceId,
    SwitcherState State,
    DateTimeOffset OccurredAt,
    SwitcherState? PreviousState = null) : IDomainEvent;
