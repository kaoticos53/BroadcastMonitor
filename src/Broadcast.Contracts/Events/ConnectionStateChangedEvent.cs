using Broadcast.Core;

namespace Broadcast.Contracts.Events;

public sealed record ConnectionStateChangedEvent(
    string DeviceId,
    ConnectionState PreviousState,
    ConnectionState CurrentState,
    DateTimeOffset OccurredAt,
    string? Reason = null) : IDomainEvent;
