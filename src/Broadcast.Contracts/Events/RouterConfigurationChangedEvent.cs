using Broadcast.Core;

namespace Broadcast.Contracts.Events;

public sealed record RouterConfigurationChangedEvent(
    string DeviceId,
    RouterConfigurationSnapshot Configuration,
    DateTimeOffset OccurredAt) : IDomainEvent;
