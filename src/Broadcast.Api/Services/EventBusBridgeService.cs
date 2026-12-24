using Broadcast.Api.Hubs;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;
using Microsoft.AspNetCore.SignalR;

namespace Broadcast.Api.Services;

public sealed class EventBusBridgeService(
    IEventBus eventBus,
    IMonitoringStateStore stateStore,
    IHubContext<MonitoringHub> hubContext,
    IServiceScopeFactory scopeFactory,
    ILogger<EventBusBridgeService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var domainEvent in eventBus.SubscribeAllAsync(stoppingToken).ConfigureAwait(false))
            {
                try
                {
                    stateStore.Apply(domainEvent);
                    await PersistEventAsync(domainEvent, stoppingToken).ConfigureAwait(false);
                    await BroadcastEventAsync(domainEvent, stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    logger.LogError(
                        ex,
                        "Failed to process domain event {EventType} for device {DeviceId}.",
                        domainEvent.GetType().Name,
                        domainEvent.DeviceId);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal graceful shutdown.
        }
    }

    private async Task PersistEventAsync(IDomainEvent domainEvent, CancellationToken cancellationToken)
    {
        switch (domainEvent)
        {
            case AlarmRaisedEvent raised:
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var alarmRepository = scope.ServiceProvider.GetRequiredService<IAlarmRepository>();
                await alarmRepository.UpsertAsync(raised.Alarm, cancellationToken).ConfigureAwait(false);
                break;
            }

            case AlarmClearedEvent cleared:
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var alarmRepository = scope.ServiceProvider.GetRequiredService<IAlarmRepository>();
                await alarmRepository.UpsertAsync(cleared.Alarm, cancellationToken).ConfigureAwait(false);
                break;
            }

            case ConnectionStateChangedEvent stateChanged:
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var deviceRepository = scope.ServiceProvider.GetRequiredService<IDeviceRepository>();
                var existing = await deviceRepository.GetByIdAsync(stateChanged.DeviceId, cancellationToken).ConfigureAwait(false);
                if (existing is not null && existing.ConnectionState != stateChanged.CurrentState)
                {
                    await deviceRepository.UpsertAsync(
                            existing with { ConnectionState = stateChanged.CurrentState },
                            cancellationToken)
                        .ConfigureAwait(false);
                }

                if (stateChanged.CurrentState == ConnectionState.Connected)
                {
                    var alarmRepository = scope.ServiceProvider.GetRequiredService<IAlarmRepository>();
                    var activeAlarms = await alarmRepository
                        .GetAllAsync(deviceId: stateChanged.DeviceId, state: AlarmState.Active, cancellationToken)
                        .ConfigureAwait(false);

                    foreach (var alarm in activeAlarms)
                    {
                        if (!string.Equals(alarm.Code, "CONNECTION_LOST", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        var cleared = alarm.Clear(stateChanged.OccurredAt);
                        await alarmRepository.UpsertAsync(cleared, cancellationToken).ConfigureAwait(false);

                        var clearedEvent = new AlarmClearedEvent(stateChanged.DeviceId, cleared, stateChanged.OccurredAt);
                        stateStore.Apply(clearedEvent);
                        await hubContext.Clients.All
                            .SendAsync(MonitoringHubEvents.AlarmCleared, clearedEvent, cancellationToken)
                            .ConfigureAwait(false);
                    }
                }
                break;
            }
        }
    }

    private async Task BroadcastEventAsync(IDomainEvent domainEvent, CancellationToken cancellationToken)
    {
        var eventName = domainEvent switch
        {
            ParameterChangedEvent => MonitoringHubEvents.ParameterChanged,
            AlarmRaisedEvent => MonitoringHubEvents.AlarmRaised,
            AlarmClearedEvent => MonitoringHubEvents.AlarmCleared,
            CrosspointChangedEvent => MonitoringHubEvents.CrosspointChanged,
            RouterInventoryChangedEvent => MonitoringHubEvents.RouterInventoryChanged,
            RouterConfigurationChangedEvent => MonitoringHubEvents.RouterConfigurationChanged,
            ConnectionStateChangedEvent => MonitoringHubEvents.ConnectionStateChanged,
            TallyChangedEvent => MonitoringHubEvents.TallyChanged,
            SwitcherStateChangedEvent => MonitoringHubEvents.SwitcherStateChanged,
            MediaRecorderStateChangedEvent => MonitoringHubEvents.MediaRecorderStateChanged,
            SignalEssenceChangedEvent => MonitoringHubEvents.SignalEssenceChanged,
            AutomationRuleTriggeredEvent => MonitoringHubEvents.AutomationRuleTriggered,
            PortLabelChangedEvent => MonitoringHubEvents.PortLabelChanged,
            IntercomStateChangedEvent => MonitoringHubEvents.IntercomStateChanged,
            _ => null
        };

        if (eventName is null)
        {
            return;
        }

        await hubContext.Clients.All.SendAsync(eventName, domainEvent, cancellationToken).ConfigureAwait(false);
    }
}
