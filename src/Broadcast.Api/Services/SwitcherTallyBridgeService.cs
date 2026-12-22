using System.Globalization;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Core;

namespace Broadcast.Api.Services;

/// <summary>
/// Bridges SwitcherStateChangedEvent notifications to an optional linked ITallyDisplay device
/// configured via Metadata["linkedTallyDeviceId"] (and optional Metadata["tallyScreen"]).
/// </summary>
public sealed class SwitcherTallyBridgeService(
    IEventBus eventBus,
    IDeviceRegistry deviceRegistry,
    ILogger<SwitcherTallyBridgeService> logger) : IHostedService
{
    private CancellationTokenSource? _subscriptionCts;
    private Task? _consumerTask;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        var cts = new CancellationTokenSource();
        _subscriptionCts = cts;
        var stream = eventBus.SubscribeAsync<SwitcherStateChangedEvent>(cts.Token);
        _consumerTask = Task.Run(() => ConsumeAsync(stream, cts.Token), CancellationToken.None);
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        var cts = Interlocked.Exchange(ref _subscriptionCts, null);
        if (cts is not null)
        {
            await cts.CancelAsync().ConfigureAwait(false);
            cts.Dispose();
        }

        var task = Interlocked.Exchange(ref _consumerTask, null);
        if (task is not null)
        {
            try
            {
                await task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Graceful stop.
            }
        }
    }

    private async Task ConsumeAsync(
        IAsyncEnumerable<SwitcherStateChangedEvent> stream,
        CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var ev in stream.ConfigureAwait(false))
            {
                await ForwardToLinkedTallyAsync(ev, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Normal graceful shutdown.
        }
    }

    private async Task ForwardToLinkedTallyAsync(
        SwitcherStateChangedEvent ev,
        CancellationToken cancellationToken)
    {
        var switcherDriver = deviceRegistry.GetDriver(ev.DeviceId);
        var metadata = switcherDriver?.Device.Metadata;
        if (metadata is null ||
            !metadata.TryGetValue("linkedTallyDeviceId", out var linkedTallyDeviceId) ||
            string.IsNullOrWhiteSpace(linkedTallyDeviceId))
        {
            return;
        }

        var targetDriver = deviceRegistry.GetDriver(linkedTallyDeviceId.Trim());
        if (targetDriver is not ITallyDisplay tallyDisplay)
        {
            return;
        }

        var screen = 0;
        if (metadata.TryGetValue("tallyScreen", out var rawScreen) &&
            int.TryParse(rawScreen, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedScreen) &&
            parsedScreen >= 0)
        {
            screen = parsedScreen;
        }

        var state = ev.State;
        foreach (var source in state.Sources)
        {
            var tally = source.Index == state.ProgramSourceIndex
                ? TallyState.Red
                : source.Index == state.PreviewSourceIndex
                    ? TallyState.Green
                    : TallyState.Off;

            var update = new UmdUpdate(
                Index: source.Index,
                Text: source.Label,
                LeftTally: tally,
                RightTally: tally,
                TextTally: TallyState.Off,
                Screen: screen);

            try
            {
                await tallyDisplay.SendUmdAsync(update, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogWarning(
                    ex,
                    "Failed to forward tally update for switcher {SwitcherId} source {SourceIndex} to {TallyDeviceId}.",
                    ev.DeviceId,
                    source.Index,
                    linkedTallyDeviceId);
            }
        }
    }
}
