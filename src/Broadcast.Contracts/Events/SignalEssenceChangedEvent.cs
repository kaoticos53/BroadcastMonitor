using Broadcast.Core;

namespace Broadcast.Contracts.Events;

public sealed record SignalEssenceChangedEvent(
    string DeviceId,
    SignalEssence Essence,
    DateTimeOffset OccurredAt,
    SignalEssence? PreviousEssence = null) : IDomainEvent;
