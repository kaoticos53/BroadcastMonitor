using Broadcast.Contracts.Events;

namespace Broadcast.Contracts;

public interface IEventBus
{
    ValueTask PublishAsync<TEvent>(TEvent @event, CancellationToken cancellationToken = default)
        where TEvent : IDomainEvent;

    IAsyncEnumerable<TEvent> SubscribeAsync<TEvent>(CancellationToken cancellationToken = default)
        where TEvent : IDomainEvent;

    IAsyncEnumerable<IDomainEvent> SubscribeAllAsync(CancellationToken cancellationToken = default);
}
