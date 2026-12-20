using Broadcast.Core;

namespace Broadcast.Contracts.Events;

public sealed record ParameterChangedEvent(
    string DeviceId,
    Parameter Parameter,
    DateTimeOffset OccurredAt,
    Parameter? PreviousParameter = null) : IDomainEvent;
