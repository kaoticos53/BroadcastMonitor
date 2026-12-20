using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;

namespace Broadcast.Infrastructure.Messaging;

public sealed class InMemoryEventBus : IEventBus, IDisposable
{
    private readonly int _subscriberChannelCapacity;
    private readonly ConcurrentDictionary<Guid, Subscription> _subscriptions = new();
    private int _disposed;

    public InMemoryEventBus(int subscriberChannelCapacity = 1024)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(subscriberChannelCapacity);
        _subscriberChannelCapacity = subscriberChannelCapacity;
    }

    public async ValueTask PublishAsync<TEvent>(TEvent @event, CancellationToken cancellationToken = default)
        where TEvent : IDomainEvent
    {
        ArgumentNullException.ThrowIfNull(@event);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);

        foreach (var (_, subscription) in _subscriptions)
        {
            if (!subscription.EventType.IsAssignableFrom(typeof(TEvent)))
            {
                continue;
            }

            try
            {
                await subscription.Channel.Writer.WriteAsync(@event, cancellationToken).ConfigureAwait(false);
            }
            catch (ChannelClosedException)
            {
                // Subscriber unsubscribed or bus was disposed concurrently.
            }
        }
    }

    public IAsyncEnumerable<TEvent> SubscribeAsync<TEvent>(CancellationToken cancellationToken = default)
        where TEvent : IDomainEvent
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);

        var (id, channel) = RegisterSubscription(typeof(TEvent));
        return ReadTypedAsync<TEvent>(id, channel, cancellationToken);
    }

    public IAsyncEnumerable<IDomainEvent> SubscribeAllAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);

        var (id, channel) = RegisterSubscription(typeof(IDomainEvent));
        return ReadAllAsync(id, channel, cancellationToken);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        foreach (var (id, subscription) in _subscriptions)
        {
            if (_subscriptions.TryRemove(id, out _))
            {
                subscription.Channel.Writer.TryComplete();
            }
        }
    }

    private (Guid Id, Channel<IDomainEvent> Channel) RegisterSubscription(Type eventType)
    {
        var id = Guid.NewGuid();
        var channel = Channel.CreateBounded<IDomainEvent>(new BoundedChannelOptions(_subscriberChannelCapacity)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait
        });

        _subscriptions[id] = new Subscription(eventType, channel);

        if (Volatile.Read(ref _disposed) == 1 && _subscriptions.TryRemove(id, out _))
        {
            channel.Writer.TryComplete();
        }

        return (id, channel);
    }

    private void Unregister(Guid id)
    {
        if (_subscriptions.TryRemove(id, out var subscription))
        {
            subscription.Channel.Writer.TryComplete();
        }
    }

    private async IAsyncEnumerable<TEvent> ReadTypedAsync<TEvent>(
        Guid id,
        Channel<IDomainEvent> channel,
        [EnumeratorCancellation] CancellationToken cancellationToken)
        where TEvent : IDomainEvent
    {
        using var registration = cancellationToken.Register(static state =>
        {
            var (bus, subId) = ((InMemoryEventBus, Guid))state!;
            bus.Unregister(subId);
        }, (this, id));

        try
        {
            await foreach (var @event in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                if (@event is TEvent typedEvent)
                {
                    yield return typedEvent;
                }
            }
        }
        finally
        {
            Unregister(id);
        }
    }

    private async IAsyncEnumerable<IDomainEvent> ReadAllAsync(
        Guid id,
        Channel<IDomainEvent> channel,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var registration = cancellationToken.Register(static state =>
        {
            var (bus, subId) = ((InMemoryEventBus, Guid))state!;
            bus.Unregister(subId);
        }, (this, id));

        try
        {
            await foreach (var @event in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                yield return @event;
            }
        }
        finally
        {
            Unregister(id);
        }
    }

    private sealed record Subscription(Type EventType, Channel<IDomainEvent> Channel);
}
