using Broadcast.Core;

namespace Broadcast.Transports;

public sealed record ExponentialBackoffOptions(
    TimeSpan InitialDelay,
    TimeSpan MaxDelay,
    double Multiplier = 2.0,
    int? MaxAttempts = 5)
{
    public static ExponentialBackoffOptions Default { get; } = new(
        InitialDelay: TimeSpan.FromMilliseconds(500),
        MaxDelay: TimeSpan.FromSeconds(30),
        Multiplier: 2.0,
        MaxAttempts: 5);
}

public sealed class ExponentialBackoffPolicy
{
    private readonly ExponentialBackoffOptions _options;
    private readonly TimeProvider _timeProvider;

    public ExponentialBackoffPolicy(
        ExponentialBackoffOptions? options = null,
        TimeProvider? timeProvider = null)
    {
        _options = options ?? ExponentialBackoffOptions.Default;
        _timeProvider = timeProvider ?? TimeProvider.System;

        if (_options.InitialDelay <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "InitialDelay must be greater than zero.");
        }

        if (_options.MaxDelay < _options.InitialDelay)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxDelay must be greater than or equal to InitialDelay.");
        }

        if (double.IsNaN(_options.Multiplier) || double.IsInfinity(_options.Multiplier) || _options.Multiplier < 1.0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Multiplier must be finite and >= 1.0.");
        }

        if (_options.MaxAttempts is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxAttempts must be greater than zero when specified.");
        }
    }

    public ExponentialBackoffOptions Options => _options;

    public TimeSpan GetDelay(int attempt)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(attempt, 1);

        var maxMs = _options.MaxDelay.TotalMilliseconds;
        var scaledMs = _options.InitialDelay.TotalMilliseconds * Math.Pow(_options.Multiplier, attempt - 1);

        if (double.IsNaN(scaledMs) || double.IsInfinity(scaledMs) || scaledMs >= maxMs)
        {
            return _options.MaxDelay;
        }

        return TimeSpan.FromMilliseconds(scaledMs);
    }

    public async Task ExecuteWithRetryAsync(
        Func<CancellationToken, Task> connectAction,
        Action<ConnectionState>? onStateChanged = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connectAction);

        var attempt = 0;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            attempt++;

            onStateChanged?.Invoke(attempt == 1 ? ConnectionState.Connecting : ConnectionState.Reconnecting);

            try
            {
                await connectAction(cancellationToken).ConfigureAwait(false);
                onStateChanged?.Invoke(ConnectionState.Connected);
                return;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                if (_options.MaxAttempts is int maxAttempts && attempt >= maxAttempts)
                {
                    onStateChanged?.Invoke(ConnectionState.Faulted);
                    throw;
                }
            }

            var delay = GetDelay(attempt);
            await Task.Delay(delay, _timeProvider, cancellationToken).ConfigureAwait(false);
        }
    }
}
