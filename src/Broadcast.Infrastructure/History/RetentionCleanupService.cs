using Broadcast.Contracts.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Broadcast.Infrastructure.History;

public sealed class RetentionCleanupService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly RetentionOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<RetentionCleanupService> _logger;

    public RetentionCleanupService(
        IServiceScopeFactory scopeFactory,
        IOptions<RetentionOptions> options,
        TimeProvider timeProvider,
        ILogger<RetentionCleanupService> logger)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _scopeFactory = scopeFactory;
        _options = options.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<RetentionCleanupResult> RunCleanupOnceAsync(CancellationToken cancellationToken = default)
    {
        if (_options.Days <= 0)
        {
            return new RetentionCleanupResult(0, 0, null);
        }

        var cutoff = _timeProvider.GetUtcNow().AddDays(-_options.Days);

        await using var scope = _scopeFactory.CreateAsyncScope();
        var telemetryRepo = scope.ServiceProvider.GetRequiredService<ITelemetryHistoryRepository>();
        var alarmHistoryRepo = scope.ServiceProvider.GetRequiredService<IAlarmHistoryRepository>();
        var auditLogRepo = scope.ServiceProvider.GetService<IAuditLogRepository>();

        var deletedTelemetry = await telemetryRepo.DeleteOlderThanAsync(cutoff, cancellationToken).ConfigureAwait(false);
        var deletedAlarms = await alarmHistoryRepo.DeleteOlderThanAsync(cutoff, cancellationToken).ConfigureAwait(false);
        var deletedAudit = auditLogRepo is null
            ? 0
            : await auditLogRepo.DeleteOlderThanAsync(cutoff, cancellationToken).ConfigureAwait(false);

        if (deletedTelemetry > 0 || deletedAlarms > 0 || deletedAudit > 0)
        {
            _logger.LogInformation(
                "Retention cleanup removed {TelemetryCount} telemetry sample(s), {AlarmCount} alarm history entry/entries, and {AuditCount} audit log entry/entries older than {Cutoff:O}.",
                deletedTelemetry,
                deletedAlarms,
                deletedAudit,
                cutoff);
        }

        return new RetentionCleanupResult(deletedTelemetry, deletedAlarms, cutoff, deletedAudit);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = _options.CleanupInterval > TimeSpan.Zero
            ? _options.CleanupInterval
            : TimeSpan.FromHours(1);

        try
        {
            await SafeRunCleanupAsync(stoppingToken).ConfigureAwait(false);

            using var timer = new PeriodicTimer(interval, _timeProvider);
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                await SafeRunCleanupAsync(stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal graceful shutdown.
        }
    }

    private async Task SafeRunCleanupAsync(CancellationToken cancellationToken)
    {
        try
        {
            await RunCleanupOnceAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Retention cleanup failed.");
        }
    }
}
