using System.Collections.Concurrent;
using System.Globalization;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Broadcast.Infrastructure.Automation;

public sealed class AutomationEngineService(
    IEventBus eventBus,
    IDeviceRegistry deviceRegistry,
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<AutomationEngineService> logger) : IHostedService, IAutomationEngine
{
    private readonly ConcurrentDictionary<string, HashSet<string>> _activeAlarmCodes = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ConnectionState> _connectionStates = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<(string DeviceId, int PortIndex), SignalPresence> _signalPresences = new();
    private readonly ConcurrentDictionary<(string DeviceId, string ParameterId), double> _numericParameters = new();
    private readonly ConcurrentDictionary<string, AutomationRuleRuntimeState> _runtimeStates = new(StringComparer.Ordinal);
    private readonly object _stateLock = new();
    private readonly SemaphoreSlim _evalLock = new(1, 1);

    private volatile bool _rulesDirty = true;
    private IReadOnlyList<AutomationRule> _cachedRules = [];
    private CancellationTokenSource? _cts;
    private Task? _consumerTask;
    private Task? _timerTask;

    public void NotifyRulesChanged() => _rulesDirty = true;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        var cts = new CancellationTokenSource();
        _cts = cts;

        // Subscribe synchronously before launching consumer task so no early events are missed.
        var stream = eventBus.SubscribeAllAsync(cts.Token);
        _consumerTask = Task.Run(() => ConsumeEventsAsync(stream, cts.Token), CancellationToken.None);
        _timerTask = Task.Run(() => TimerLoopAsync(cts.Token), CancellationToken.None);
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        var cts = Interlocked.Exchange(ref _cts, null);
        if (cts is not null)
        {
            await cts.CancelAsync().ConfigureAwait(false);
            cts.Dispose();
        }

        var consumer = Interlocked.Exchange(ref _consumerTask, null);
        var timer = Interlocked.Exchange(ref _timerTask, null);

        foreach (var task in new[] { consumer, timer })
        {
            if (task is null) continue;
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

    public async Task EvaluatePendingAsync(CancellationToken cancellationToken = default)
    {
        await _evalLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var rules = await GetRulesCachedAsync(cancellationToken).ConfigureAwait(false);
            if (rules.Count == 0)
            {
                return;
            }

            var now = timeProvider.GetUtcNow();
            var toExecute = new List<(AutomationRule Rule, string Summary)>();

            foreach (var rule in rules)
            {
                var (conditionMet, summary) = EvaluateTriggerState(rule);
                var currentState = _runtimeStates.GetValueOrDefault(rule.Id, AutomationRuleRuntimeState.Empty);
                var outcome = AutomationRuleEvaluator.EvaluateCondition(rule, conditionMet, now, currentState);
                _runtimeStates[rule.Id] = outcome.NextState;

                if (outcome.ShouldFire)
                {
                    toExecute.Add((rule, summary));
                }
            }

            foreach (var (rule, summary) in toExecute)
            {
                await ExecuteRuleAsync(rule, summary, dryRun: false, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _evalLock.Release();
        }
    }

    public async Task<AutomationExecutionRecord> ExecuteRuleAsync(
        AutomationRule rule,
        string triggerSummary,
        bool dryRun,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rule);

        var results = new List<AutomationActionResult>(rule.Actions.Count);
        foreach (var action in rule.Actions)
        {
            results.Add(await ExecuteActionAsync(action, dryRun, cancellationToken).ConfigureAwait(false));
        }

        var now = timeProvider.GetUtcNow();
        var record = new AutomationExecutionRecord(
            Id: 0,
            RuleId: rule.Id,
            RuleName: rule.Name,
            SourceDeviceId: rule.SourceDeviceId,
            TriggerSummary: triggerSummary,
            DryRun: dryRun,
            AllSucceeded: results.All(r => r.Succeeded),
            ActionResults: results,
            ExecutedAt: now);

        if (dryRun)
        {
            return record;
        }

        AutomationExecutionRecord persisted;
        await using (var scope = scopeFactory.CreateAsyncScope())
        {
            var repo = scope.ServiceProvider.GetRequiredService<IAutomationRuleRepository>();
            persisted = await repo.AppendExecutionAsync(record, cancellationToken).ConfigureAwait(false);

            var auditRepo = scope.ServiceProvider.GetService<IAuditLogRepository>();
            if (auditRepo is not null)
            {
                await auditRepo.AppendAsync(
                        new AuditLogEntry(
                            Id: 0,
                            Timestamp: now,
                            Actor: "automation-engine",
                            Role: "System",
                            Action: "AUTOMATION_RULE_TRIGGERED",
                            TargetId: rule.Id,
                            Details: $"source={rule.SourceDeviceId} trigger={triggerSummary} ok={persisted.AllSucceeded}",
                            Succeeded: persisted.AllSucceeded),
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        await eventBus.PublishAsync(
                new AutomationRuleTriggeredEvent(rule.SourceDeviceId, persisted, now),
                cancellationToken)
            .ConfigureAwait(false);

        return persisted;
    }

    private async Task ConsumeEventsAsync(IAsyncEnumerable<IDomainEvent> stream, CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var ev in stream.ConfigureAwait(false))
            {
                var relevant = UpdateStateFromEvent(ev);
                if (relevant)
                {
                    try
                    {
                        await EvaluatePendingAsync(cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        logger.LogWarning(ex, "Error evaluating automation rules after {EventType}.", ev.GetType().Name);
                    }
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Normal graceful shutdown.
        }
    }

    private async Task TimerLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(250), timeProvider);
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                try
                {
                    await EvaluatePendingAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Error during scheduled automation rule evaluation.");
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Normal graceful shutdown.
        }
    }

    private bool UpdateStateFromEvent(IDomainEvent ev)
    {
        switch (ev)
        {
            case AlarmRaisedEvent raised:
                lock (_stateLock)
                {
                    var codes = _activeAlarmCodes.GetOrAdd(raised.DeviceId, _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                    codes.Add(raised.Alarm.Code);
                }
                return true;

            case AlarmClearedEvent cleared:
                lock (_stateLock)
                {
                    if (_activeAlarmCodes.TryGetValue(cleared.DeviceId, out var codes))
                    {
                        codes.Remove(cleared.Alarm.Code);
                    }
                }
                return true;

            case ConnectionStateChangedEvent conn:
                _connectionStates[conn.DeviceId] = conn.CurrentState;
                return true;

            case SignalEssenceChangedEvent essence:
                _signalPresences[(essence.DeviceId, essence.Essence.SourcePortIndex)] = essence.Essence.Presence;
                return true;

            case ParameterChangedEvent param when TryToDouble(param.Parameter.Value, out var numeric):
                _numericParameters[(param.DeviceId, param.Parameter.Id)] = numeric;
                return true;

            default:
                return false;
        }
    }

    private (bool ConditionMet, string Summary) EvaluateTriggerState(AutomationRule rule)
    {
        switch (rule.TriggerKind)
        {
            case AutomationTriggerKind.AlarmActive:
                lock (_stateLock)
                {
                    if (!_activeAlarmCodes.TryGetValue(rule.SourceDeviceId, out var codes) || codes.Count == 0)
                    {
                        return (false, string.Empty);
                    }
                    if (string.IsNullOrWhiteSpace(rule.AlarmCode))
                    {
                        return (true, $"AlarmActive({string.Join(',', codes)})");
                    }
                    var matched = codes.Contains(rule.AlarmCode);
                    return (matched, matched ? $"AlarmActive({rule.AlarmCode})" : string.Empty);
                }

            case AutomationTriggerKind.ConnectionLost:
                var conn = _connectionStates.GetValueOrDefault(rule.SourceDeviceId, ConnectionState.Connected);
                var driverState = deviceRegistry.GetDriver(rule.SourceDeviceId)?.ConnectionState;
                var effective = driverState ?? conn;
                var lost = effective is ConnectionState.Disconnected or ConnectionState.Faulted;
                return (lost, lost ? $"ConnectionLost({effective})" : string.Empty);

            case AutomationTriggerKind.SignalLos:
                if (rule.PortIndex.HasValue &&
                    _signalPresences.TryGetValue((rule.SourceDeviceId, rule.PortIndex.Value), out var presence))
                {
                    var isLos = presence == SignalPresence.LossOfSignal;
                    if (isLos) return (true, $"SignalLos(port={rule.PortIndex.Value})");
                }
                else
                {
                    foreach (var kvp in _signalPresences)
                    {
                        if (string.Equals(kvp.Key.DeviceId, rule.SourceDeviceId, StringComparison.Ordinal) &&
                            kvp.Value == SignalPresence.LossOfSignal)
                        {
                            return (true, $"SignalLos(port={kvp.Key.PortIndex})");
                        }
                    }
                }

                lock (_stateLock)
                {
                    if (_activeAlarmCodes.TryGetValue(rule.SourceDeviceId, out var codes) && codes.Contains("SIGNAL_LOS"))
                    {
                        return (true, "SignalLos(alarm=SIGNAL_LOS)");
                    }
                }
                return (false, string.Empty);

            case AutomationTriggerKind.ParameterThreshold:
                if (string.IsNullOrWhiteSpace(rule.ParameterId) ||
                    !rule.ComparisonOperator.HasValue ||
                    !rule.ThresholdValue.HasValue)
                {
                    return (false, string.Empty);
                }

                if (!_numericParameters.TryGetValue((rule.SourceDeviceId, rule.ParameterId), out var current))
                {
                    return (false, string.Empty);
                }

                var hit = AutomationRuleEvaluator.MatchesThreshold(
                    rule.ComparisonOperator.Value,
                    rule.ThresholdValue.Value,
                    current);
                return (hit, hit ? $"Threshold({rule.ParameterId}={current} {rule.ComparisonOperator.Value} {rule.ThresholdValue.Value})" : string.Empty);

            default:
                return (false, string.Empty);
        }
    }

    private async Task<AutomationActionResult> ExecuteActionAsync(
        AutomationActionSpec action,
        bool dryRun,
        CancellationToken cancellationToken)
    {
        try
        {
            switch (action.Kind)
            {
                case AutomationActionKind.ExecuteSalvo:
                {
                    if (string.IsNullOrWhiteSpace(action.SalvoId))
                    {
                        return new AutomationActionResult(action.Kind, false, "SalvoId is required.");
                    }

                    await using var scope = scopeFactory.CreateAsyncScope();
                    var salvoRepo = scope.ServiceProvider.GetRequiredService<ISalvoRepository>();
                    var salvo = await salvoRepo.GetByIdAsync(action.SalvoId, cancellationToken).ConfigureAwait(false);
                    if (salvo is null)
                    {
                        return new AutomationActionResult(action.Kind, false, $"Salvo '{action.SalvoId}' not found.");
                    }

                    if (dryRun)
                    {
                        return new AutomationActionResult(action.Kind, true, $"[DRY-RUN] Would execute salvo '{salvo.Name}' ({salvo.Entries.Count} entries).");
                    }

                    var succeeded = 0;
                    var failed = 0;
                    foreach (var entry in salvo.Entries)
                    {
                        var driver = deviceRegistry.GetDriver(entry.DeviceId);
                        if (driver is not IRouterControl router)
                        {
                            failed++;
                            continue;
                        }
                        try
                        {
                            await router.TakeAsync(entry.DestinationIndex, entry.SourceIndex, string.IsNullOrWhiteSpace(entry.Level) ? "Video" : entry.Level, cancellationToken)
                                .ConfigureAwait(false);
                            succeeded++;
                        }
                        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                        {
                            throw;
                        }
                        catch
                        {
                            failed++;
                        }
                    }

                    return new AutomationActionResult(
                        action.Kind,
                        failed == 0,
                        $"Executed salvo '{salvo.Name}': {succeeded} succeeded, {failed} failed.");
                }

                case AutomationActionKind.RouteCrosspoint:
                {
                    if (string.IsNullOrWhiteSpace(action.TargetDeviceId) || !action.DestinationIndex.HasValue || !action.SourceIndex.HasValue)
                    {
                        return new AutomationActionResult(action.Kind, false, "TargetDeviceId, DestinationIndex, and SourceIndex are required.");
                    }

                    var driver = deviceRegistry.GetDriver(action.TargetDeviceId);
                    if (driver is not IRouterControl router)
                    {
                        return new AutomationActionResult(action.Kind, false, $"Device '{action.TargetDeviceId}' does not support RouterControl.");
                    }

                    var level = string.IsNullOrWhiteSpace(action.Level) ? "Video" : action.Level;
                    if (dryRun)
                    {
                        return new AutomationActionResult(action.Kind, true, $"[DRY-RUN] Would route {action.TargetDeviceId} Out {action.DestinationIndex} ← In {action.SourceIndex} ({level}).");
                    }

                    await router.TakeAsync(action.DestinationIndex.Value, action.SourceIndex.Value, level, cancellationToken)
                        .ConfigureAwait(false);
                    return new AutomationActionResult(action.Kind, true, $"Routed {action.TargetDeviceId} Out {action.DestinationIndex} ← In {action.SourceIndex} ({level}).");
                }

                case AutomationActionKind.SendTally:
                {
                    if (string.IsNullOrWhiteSpace(action.TargetDeviceId) || !action.TallyIndex.HasValue)
                    {
                        return new AutomationActionResult(action.Kind, false, "TargetDeviceId and TallyIndex are required.");
                    }

                    var driver = deviceRegistry.GetDriver(action.TargetDeviceId);
                    if (driver is not ITallyDisplay tallyDisplay)
                    {
                        return new AutomationActionResult(action.Kind, false, $"Device '{action.TargetDeviceId}' does not support TallyDisplay.");
                    }

                    var tallyState = action.TallyState ?? TallyState.Amber;
                    var text = action.TallyText ?? "AUTO";
                    if (dryRun)
                    {
                        return new AutomationActionResult(action.Kind, true, $"[DRY-RUN] Would send UMD '{text}' ({tallyState}) to {action.TargetDeviceId}[{action.TallyIndex}].");
                    }

                    await tallyDisplay.SendUmdAsync(
                            new UmdUpdate(action.TallyIndex.Value, text, tallyState, tallyState, TallyState.Off, action.TallyScreen),
                            cancellationToken)
                        .ConfigureAwait(false);
                    return new AutomationActionResult(action.Kind, true, $"Sent UMD '{text}' ({tallyState}) to {action.TargetDeviceId}[{action.TallyIndex}].");
                }

                case AutomationActionKind.LockOutput:
                {
                    if (string.IsNullOrWhiteSpace(action.TargetDeviceId) || !action.DestinationIndex.HasValue)
                    {
                        return new AutomationActionResult(action.Kind, false, "TargetDeviceId and DestinationIndex are required.");
                    }

                    var driver = deviceRegistry.GetDriver(action.TargetDeviceId);
                    if (driver is not IRouterLockControl lockControl)
                    {
                        return new AutomationActionResult(action.Kind, false, $"Device '{action.TargetDeviceId}' does not support RouterLockControl.");
                    }

                    var locked = action.LockState ?? true;
                    var level = string.IsNullOrWhiteSpace(action.Level) ? "Video" : action.Level;
                    if (dryRun)
                    {
                        return new AutomationActionResult(action.Kind, true, $"[DRY-RUN] Would {(locked ? "lock" : "unlock")} {action.TargetDeviceId} Out {action.DestinationIndex} ({level}).");
                    }

                    await lockControl.SetOutputLockAsync(action.DestinationIndex.Value, locked, level, false, cancellationToken)
                        .ConfigureAwait(false);
                    return new AutomationActionResult(action.Kind, true, $"{(locked ? "Locked" : "Unlocked")} {action.TargetDeviceId} Out {action.DestinationIndex} ({level}).");
                }

                default:
                    return new AutomationActionResult(action.Kind, false, $"Unsupported action kind '{action.Kind}'.");
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new AutomationActionResult(action.Kind, false, ex.Message);
        }
    }

    private async Task<IReadOnlyList<AutomationRule>> GetRulesCachedAsync(CancellationToken cancellationToken)
    {
        if (!_rulesDirty)
        {
            return _cachedRules;
        }

        await using var scope = scopeFactory.CreateAsyncScope();
        var repo = scope.ServiceProvider.GetRequiredService<IAutomationRuleRepository>();
        var loaded = await repo.GetAllAsync(cancellationToken).ConfigureAwait(false);
        _cachedRules = loaded;
        _rulesDirty = false;
        return loaded;
    }

    private static bool TryToDouble(object? raw, out double result)
    {
        switch (raw)
        {
            case null:
                result = 0;
                return false;
            case double d:
                result = d;
                return double.IsFinite(d);
            case float f:
                result = f;
                return float.IsFinite(f);
            case int i:
                result = i;
                return true;
            case long l:
                result = l;
                return true;
            case decimal m:
                result = (double)m;
                return true;
            default:
                return double.TryParse(Convert.ToString(raw, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out result);
        }
    }
}
