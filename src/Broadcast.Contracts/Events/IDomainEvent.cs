namespace Broadcast.Contracts.Events;

public interface IDomainEvent
{
    string DeviceId { get; }
    DateTimeOffset OccurredAt { get; }
}
