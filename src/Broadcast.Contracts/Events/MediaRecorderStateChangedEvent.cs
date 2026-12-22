using Broadcast.Core;

namespace Broadcast.Contracts.Events;

public sealed record MediaRecorderStateChangedEvent(
    string DeviceId,
    MediaRecorderState State,
    DateTimeOffset OccurredAt) : IDomainEvent;
