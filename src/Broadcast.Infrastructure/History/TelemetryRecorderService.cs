using System.Globalization;
using System.Text.Json;
using System.Threading.Channels;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Core;
using Broadcast.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Broadcast.Infrastructure.History;

public sealed class TelemetryRecorderService : BackgroundService
{
    private readonly IEventBus _eventBus;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TelemetryRecorderOptions _options;
    private readonly ILogger<TelemetryRecorderService> _logger;
    private readonly Channel<HistoryWorkItem> _buffer;
    private IAsyncEnumerable<IDomainEvent>? _eventStream;
    private CancellationTokenSource? _subscriptionCts;
    private CancellationToken _subscriptionToken;

    public TelemetryRecorderService(
        IEventBus eventBus,
        IServiceScopeFactory scopeFactory,
        IOptions<TelemetryRecorderOptions> options,
        ILogger<TelemetryRecorderService> logger)
    {
        ArgumentNullException.ThrowIfNull(eventBus);
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);

        _eventBus = eventBus;
        _scopeFactory = scopeFactory;
        _options = options.Value;
        _logger = logger;

        var capacity = Math.Max(1, _options.BufferCapacity);
        _buffer = Channel.CreateBounded<HistoryWorkItem>(new BoundedChannelOptions(capacity)
        {
            SingleReader = true,
            SingleWriter = true,
            FullMode = BoundedChannelFullMode.DropOldest
        });
    }

    public static bool TryExtractNumericValue(object? value, out double numericValue)
    {
        switch (value)
        {
            case null:
            case bool:
                numericValue = 0;
                return false;
            case byte b:
                numericValue = b;
                return true;
            case sbyte sb:
                numericValue = sb;
                return true;
            case short s:
                numericValue = s;
                return true;
            case ushort us:
                numericValue = us;
                return true;
            case int i:
                numericValue = i;
                return true;
            case uint ui:
                numericValue = ui;
                return true;
            case long l:
                numericValue = l;
                return true;
            case ulong ul:
                numericValue = ul;
                return true;
            case float f when float.IsFinite(f):
                numericValue = f;
                return true;
            case double d when double.IsFinite(d):
                numericValue = d;
                return true;
            case decimal m:
                numericValue = (double)m;
                return double.IsFinite(numericValue);
            case JsonElement element when element.ValueKind == JsonValueKind.Number && element.TryGetDouble(out var jd) && double.IsFinite(jd):
                numericValue = jd;
                return true;
            case JsonElement element when element.ValueKind == JsonValueKind.String:
                return double.TryParse(element.GetString(), NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out numericValue)
                    && double.IsFinite(numericValue);
            case string str:
                return double.TryParse(str, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out numericValue)
                    && double.IsFinite(numericValue);
            default:
                numericValue = 0;
                return false;
        }
    }

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        // Subscribe synchronously before returning so events published immediately
        // after StartAsync cannot be missed before ExecuteAsync begins running.
        _subscriptionCts = new CancellationTokenSource();
        _subscriptionToken = _subscriptionCts.Token;
        _eventStream = _eventBus.SubscribeAllAsync(_subscriptionToken);
        return base.StartAsync(cancellationToken);
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await base.StopAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            var cts = Interlocked.Exchange(ref _subscriptionCts, null);
            if (cts is not null)
            {
                await cts.CancelAsync().ConfigureAwait(false);
                cts.Dispose();
            }
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var eventStream = _eventStream ?? _eventBus.SubscribeAllAsync(stoppingToken);
        var ingestTask = IngestEventsAsync(eventStream, stoppingToken);
        var flushTask = FlushBatchesAsync(stoppingToken);

        await Task.WhenAll(ingestTask, flushTask).ConfigureAwait(false);
    }

    private async Task IngestEventsAsync(IAsyncEnumerable<IDomainEvent> eventStream, CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var domainEvent in eventStream.WithCancellation(stoppingToken).ConfigureAwait(false))
            {
                if (TryMapEvent(domainEvent, out var workItem))
                {
                    _buffer.Writer.TryWrite(workItem);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested || _subscriptionToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Telemetry recorder event ingestion stopped unexpectedly.");
        }
        finally
        {
            _buffer.Writer.TryComplete();
        }
    }

    private async Task FlushBatchesAsync(CancellationToken stoppingToken)
    {
        var maxBatchSize = Math.Max(1, _options.MaxBatchSize);
        var flushInterval = _options.FlushInterval > TimeSpan.Zero
            ? _options.FlushInterval
            : TimeSpan.FromSeconds(1);

        var telemetryBatch = new List<TelemetrySampleEntity>(maxBatchSize);
        var alarmBatch = new List<AlarmHistoryEntity>(maxBatchSize);

        try
        {
            while (await _buffer.Reader.WaitToReadAsync(stoppingToken).ConfigureAwait(false))
            {
                using var windowCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                windowCts.CancelAfter(flushInterval);

                try
                {
                    while (telemetryBatch.Count + alarmBatch.Count < maxBatchSize)
                    {
                        while (_buffer.Reader.TryRead(out var item))
                        {
                            AppendItem(item, telemetryBatch, alarmBatch);
                            if (telemetryBatch.Count + alarmBatch.Count >= maxBatchSize)
                            {
                                break;
                            }
                        }

                        if (telemetryBatch.Count + alarmBatch.Count >= maxBatchSize)
                        {
                            break;
                        }

                        if (!await _buffer.Reader.WaitToReadAsync(windowCts.Token).ConfigureAwait(false))
                        {
                            break;
                        }
                    }
                }
                catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
                {
                    // Flush window elapsed.
                }

                await FlushPendingAsync(telemetryBatch, alarmBatch, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Drain any remaining buffered items before stopping.
        }

        while (_buffer.Reader.TryRead(out var remaining))
        {
            AppendItem(remaining, telemetryBatch, alarmBatch);
        }

        if (telemetryBatch.Count > 0 || alarmBatch.Count > 0)
        {
            await FlushPendingAsync(telemetryBatch, alarmBatch, CancellationToken.None).ConfigureAwait(false);
        }
    }

    private async Task FlushPendingAsync(
        List<TelemetrySampleEntity> telemetryBatch,
        List<AlarmHistoryEntity> alarmBatch,
        CancellationToken cancellationToken)
    {
        if (telemetryBatch.Count == 0 && alarmBatch.Count == 0)
        {
            return;
        }

        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            if (telemetryBatch.Count > 0)
            {
                await dbContext.TelemetrySamples.AddRangeAsync(telemetryBatch, cancellationToken).ConfigureAwait(false);
            }

            if (alarmBatch.Count > 0)
            {
                await dbContext.AlarmHistory.AddRangeAsync(alarmBatch, cancellationToken).ConfigureAwait(false);
            }

            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Shutdown interrupted write.
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Failed to flush history batch ({TelemetryCount} telemetry samples, {AlarmCount} alarm entries).",
                telemetryBatch.Count,
                alarmBatch.Count);
        }
        finally
        {
            telemetryBatch.Clear();
            alarmBatch.Clear();
        }
    }

    private static bool TryMapEvent(IDomainEvent domainEvent, out HistoryWorkItem workItem)
    {
        switch (domainEvent)
        {
            case ParameterChangedEvent paramChanged
                when paramChanged.Parameter.IsValid && TryExtractNumericValue(paramChanged.Parameter.Value, out var numericValue):
                workItem = HistoryWorkItem.ForTelemetry(new TelemetrySampleEntity
                {
                    DeviceId = paramChanged.DeviceId,
                    ParameterId = paramChanged.Parameter.Id,
                    NumericValue = numericValue,
                    Timestamp = paramChanged.Parameter.Timestamp.ToUniversalTime()
                });
                return true;

            case AlarmRaisedEvent raised:
                workItem = HistoryWorkItem.ForAlarm(ToAlarmHistoryEntity(raised.Alarm));
                return true;

            case AlarmAcknowledgedEvent acknowledged:
                workItem = HistoryWorkItem.ForAlarm(ToAlarmHistoryEntity(acknowledged.Alarm));
                return true;

            case AlarmClearedEvent cleared:
                workItem = HistoryWorkItem.ForAlarm(ToAlarmHistoryEntity(cleared.Alarm));
                return true;

            default:
                workItem = default;
                return false;
        }
    }

    private static AlarmHistoryEntity ToAlarmHistoryEntity(Alarm alarm) => new()
    {
        AlarmId = alarm.Id,
        DeviceId = alarm.DeviceId,
        Severity = alarm.Severity,
        State = alarm.State,
        Message = alarm.Message,
        RaisedAt = alarm.RaisedAt.ToUniversalTime(),
        AckedAt = alarm.AckedAt?.ToUniversalTime(),
        ClearedAt = alarm.ClearedAt?.ToUniversalTime()
    };

    private static void AppendItem(
        HistoryWorkItem item,
        List<TelemetrySampleEntity> telemetryBatch,
        List<AlarmHistoryEntity> alarmBatch)
    {
        if (item.Telemetry is not null)
        {
            telemetryBatch.Add(item.Telemetry);
        }
        else if (item.Alarm is not null)
        {
            alarmBatch.Add(item.Alarm);
        }
    }

    private readonly record struct HistoryWorkItem(TelemetrySampleEntity? Telemetry, AlarmHistoryEntity? Alarm)
    {
        public static HistoryWorkItem ForTelemetry(TelemetrySampleEntity entity) => new(entity, null);
        public static HistoryWorkItem ForAlarm(AlarmHistoryEntity entity) => new(null, entity);
    }
}
