using System.Collections.Concurrent;
using Broadcast.Contracts;

namespace Broadcast.Infrastructure.Scheduling;

public sealed class PollingScheduler : IPollingScheduler
{
    private readonly TimeProvider _timeProvider;
    private readonly Action<string, Exception>? _onError;
    private readonly ConcurrentDictionary<string, ScheduledJob> _jobs = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _shutdownCts = new();
    private int _disposed;

    public PollingScheduler(TimeProvider? timeProvider = null, Action<string, Exception>? onError = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _onError = onError;
    }

    public IReadOnlyCollection<string> ActiveJobs => _jobs.Keys.ToArray();

    public void StartJob(
        string jobId,
        TimeSpan interval,
        Func<CancellationToken, Task> callback,
        bool runImmediately = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jobId);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(interval, TimeSpan.Zero);
        ArgumentNullException.ThrowIfNull(callback);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);

        var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(_shutdownCts.Token, cancellationToken);
        var job = new ScheduledJob(linkedCts);

        if (!_jobs.TryAdd(jobId, job))
        {
            linkedCts.Dispose();
            throw new InvalidOperationException($"A polling job with id '{jobId}' is already registered.");
        }

        job.RunnerTask = RunJobLoopAsync(jobId, job, interval, callback, runImmediately, linkedCts.Token);
    }

    public void StartTelemetryPolling(
        string deviceId,
        ITelemetryProvider telemetryProvider,
        TimeSpan interval,
        bool runImmediately = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        ArgumentNullException.ThrowIfNull(telemetryProvider);

        StartJob(
            jobId: $"telemetry:{deviceId}",
            interval: interval,
            callback: ct => telemetryProvider.PollParametersAsync(ct),
            runImmediately: runImmediately,
            cancellationToken: cancellationToken);
    }

    public async Task StopJobAsync(string jobId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jobId);

        if (!_jobs.TryRemove(jobId, out var job))
        {
            return;
        }

        await CancelAndWaitAsync(job).ConfigureAwait(false);
    }

    public async Task StopAllAsync()
    {
        var jobs = new List<ScheduledJob>();

        foreach (var (jobId, _) in _jobs)
        {
            if (_jobs.TryRemove(jobId, out var job))
            {
                jobs.Add(job);
            }
        }

        foreach (var job in jobs)
        {
            await CancelAndWaitAsync(job).ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await _shutdownCts.CancelAsync().ConfigureAwait(false);
        await StopAllAsync().ConfigureAwait(false);
        _shutdownCts.Dispose();
    }

    private async Task RunJobLoopAsync(
        string jobId,
        ScheduledJob job,
        TimeSpan interval,
        Func<CancellationToken, Task> callback,
        bool runImmediately,
        CancellationToken cancellationToken)
    {
        try
        {
            using var timer = new PeriodicTimer(interval, _timeProvider);

            if (runImmediately)
            {
                await ExecuteTickAsync(jobId, callback, cancellationToken).ConfigureAwait(false);
            }

            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                await ExecuteTickAsync(jobId, callback, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Expected on job stop or scheduler disposal.
        }
        finally
        {
            _jobs.TryRemove(new KeyValuePair<string, ScheduledJob>(jobId, job));
        }
    }

    private async Task ExecuteTickAsync(
        string jobId,
        Func<CancellationToken, Task> callback,
        CancellationToken cancellationToken)
    {
        try
        {
            await callback(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _onError?.Invoke(jobId, ex);
        }
    }

    private static async Task CancelAndWaitAsync(ScheduledJob job)
    {
        try
        {
            await job.Cts.CancelAsync().ConfigureAwait(false);
            await job.RunnerTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Expected when cancelling the job.
        }
        finally
        {
            job.Cts.Dispose();
        }
    }

    private sealed class ScheduledJob(CancellationTokenSource cts)
    {
        public CancellationTokenSource Cts { get; } = cts;
        public Task RunnerTask { get; set; } = Task.CompletedTask;
    }
}
