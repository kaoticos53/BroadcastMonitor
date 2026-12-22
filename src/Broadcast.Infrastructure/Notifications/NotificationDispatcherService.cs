using System.Collections.Concurrent;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Broadcast.Infrastructure.Notifications;

public sealed class NotificationDispatcherService(
    IEventBus eventBus,
    IServiceScopeFactory scopeFactory,
    IDeviceRegistry deviceRegistry,
    IMonitoringStateStore stateStore,
    INotificationSender sender,
    TimeProvider timeProvider,
    ILogger<NotificationDispatcherService> logger) : BackgroundService, INotificationDispatcher
{
    private readonly ConcurrentDictionary<string, DateTimeOffset> _lastSentByKey = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, Alarm>> _activeAlarmsByDevice = new(StringComparer.Ordinal);
    private CancellationTokenSource? _subscriptionCts;
    private Task? _consumerTask;

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        var cts = new CancellationTokenSource();
        _subscriptionCts = cts;
        var stream = eventBus.SubscribeAllAsync(cts.Token);
        _consumerTask = Task.Run(() => ConsumeEventsAsync(stream, cts.Token), CancellationToken.None);
        return Task.CompletedTask;
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.CompletedTask;

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        var cts = Interlocked.Exchange(ref _subscriptionCts, null);
        if (cts is not null)
        {
            await cts.CancelAsync().ConfigureAwait(false);
            if (_consumerTask is not null)
            {
                try
                {
                    await _consumerTask.WaitAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // Expected on shutdown.
                }
            }

            cts.Dispose();
        }

        await base.StopAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<NotificationDeliveryResult> SendTestAsync(
        string channelId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(channelId);

        NotificationChannelConfig? channel;
        await using (var scope = scopeFactory.CreateAsyncScope())
        {
            var repo = scope.ServiceProvider.GetRequiredService<INotificationChannelRepository>();
            channel = await repo.GetByIdAsync(channelId, cancellationToken).ConfigureAwait(false);
        }

        if (channel is null)
        {
            throw new KeyNotFoundException($"Notification channel '{channelId}' not found.");
        }

        var now = timeProvider.GetUtcNow();
        var message = new NotificationMessage(
            EventType: "NotificationTest",
            DeviceId: "broadcast-monitor",
            AlarmId: "test-alarm",
            AlarmCode: "TEST_NOTIFICATION",
            Severity: AlarmSeverity.Ok,
            Summary: $"Test notification for channel '{channel.Name}'.",
            OccurredAt: now,
            IsTest: true);

        return await sender.SendAsync(channel, message, cancellationToken).ConfigureAwait(false);
    }

    private async Task ConsumeEventsAsync(IAsyncEnumerable<IDomainEvent> stream, CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var domainEvent in stream.ConfigureAwait(false))
            {
                try
                {
                    switch (domainEvent)
                    {
                        case AlarmRaisedEvent raised:
                        {
                            var map = _activeAlarmsByDevice.GetOrAdd(
                                raised.DeviceId,
                                _ => new ConcurrentDictionary<string, Alarm>(StringComparer.Ordinal));
                            map[raised.Alarm.Id] = raised.Alarm;
                            await HandleAlarmRaisedAsync(raised, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        case AlarmClearedEvent cleared:
                        {
                            if (_activeAlarmsByDevice.TryGetValue(cleared.DeviceId, out var map))
                            {
                                map.TryRemove(cleared.Alarm.Id, out _);
                            }

                            break;
                        }
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Error dispatching notifications for event {EventType}.", domainEvent.GetType().Name);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Graceful shutdown.
        }
    }

    private async Task HandleAlarmRaisedAsync(AlarmRaisedEvent raised, CancellationToken cancellationToken)
    {
        IReadOnlyList<NotificationChannelConfig> channels;
        TopologyLayout? topology;

        await using (var scope = scopeFactory.CreateAsyncScope())
        {
            var repo = scope.ServiceProvider.GetRequiredService<INotificationChannelRepository>();
            var topologyRepo = scope.ServiceProvider.GetRequiredService<ITopologyRepository>();
            channels = await repo.GetAllAsync(cancellationToken).ConfigureAwait(false);
            topology = await topologyRepo.GetByIdAsync("default", cancellationToken).ConfigureAwait(false);
        }

        if (channels.Count == 0)
        {
            return;
        }

        var deviceStates = BuildDeviceStates();
        var now = timeProvider.GetUtcNow();

        foreach (var channel in channels)
        {
            var decision = AlarmCorrelationPolicy.Evaluate(
                channel,
                raised.Alarm,
                topology,
                deviceStates,
                _lastSentByKey,
                now);

            if (decision.Decision != NotificationDecisionKind.Send)
            {
                logger.LogDebug(
                    "Notification suppressed for channel {ChannelId} alarm {AlarmCode}: {Reason}",
                    channel.Id,
                    raised.Alarm.Code,
                    decision.Reason);
                continue;
            }

            var cooldownKey = AlarmCorrelationPolicy.BuildCooldownKey(channel.Id, raised.Alarm.DeviceId, raised.Alarm.Code);
            _lastSentByKey[cooldownKey] = now;

            var message = new NotificationMessage(
                EventType: "AlarmRaised",
                DeviceId: raised.Alarm.DeviceId,
                AlarmId: raised.Alarm.Id,
                AlarmCode: raised.Alarm.Code,
                Severity: raised.Alarm.Severity,
                Summary: raised.Alarm.Message,
                OccurredAt: raised.OccurredAt);

            var result = await sender.SendAsync(channel, message, cancellationToken).ConfigureAwait(false);
            if (!result.Succeeded)
            {
                var masked = NotificationSecretMasker.MaskTarget(channel.Kind, channel.TargetUrlOrHost);
                logger.LogWarning(
                    "Notification delivery failed for channel {ChannelId} ({Target}): {Message}",
                    channel.Id,
                    masked,
                    result.Message);
            }
        }
    }

    private IReadOnlyDictionary<string, SignalDeviceState> BuildDeviceStates()
    {
        var states = new Dictionary<string, SignalDeviceState>(StringComparer.Ordinal);
        foreach (var driver in deviceRegistry.GetDrivers())
        {
            var deviceId = driver.Device.Id;
            var connState = stateStore.GetConnectionState(deviceId) ?? driver.ConnectionState;
            var alarms = _activeAlarmsByDevice.TryGetValue(deviceId, out var map)
                ? map.Values.ToArray()
                : Array.Empty<Alarm>();
            var crosspoints = stateStore.GetCrosspoints(deviceId);
            states[deviceId] = new SignalDeviceState(deviceId, connState, alarms, crosspoints);
        }

        // Also include devices known only through active alarms (e.g., unit tests without registered drivers).
        foreach (var (deviceId, map) in _activeAlarmsByDevice)
        {
            if (!states.ContainsKey(deviceId))
            {
                states[deviceId] = new SignalDeviceState(deviceId, ConnectionState.Connected, map.Values.ToArray(), Array.Empty<Crosspoint>());
            }
        }

        return states;
    }
}
