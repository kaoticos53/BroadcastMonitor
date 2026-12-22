using Broadcast.Simulators.Profiles;

namespace Broadcast.Simulators;

public sealed class FaultInjector(FaultInjectionOptions? options = null)
{
    private readonly FaultInjectionOptions _options = options ?? new FaultInjectionOptions();
    private int _commandCounter;
    private int _extraLatencyMs;

    public FaultInjectionOptions Options => _options;

    public int ExtraLatencyMs => Volatile.Read(ref _extraLatencyMs);

    public int SetExtraLatency(int latencyMs)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(latencyMs);
        Interlocked.Exchange(ref _extraLatencyMs, latencyMs);
        return latencyMs;
    }

    public int ToggleHighLatency(int highLatencyMs = 400)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(highLatencyMs);
        while (true)
        {
            var current = Volatile.Read(ref _extraLatencyMs);
            var next = current > 0 ? 0 : highLatencyMs;
            if (Interlocked.CompareExchange(ref _extraLatencyMs, next, current) == current)
            {
                return next;
            }
        }
    }

    public async Task ApplyResponseDelayAsync(CancellationToken cancellationToken)
    {
        var baseDelay = Math.Max(0, _options.ResponseDelayMs) + Volatile.Read(ref _extraLatencyMs);
        var jitter = _options.JitterMs > 0 ? Random.Shared.Next(0, _options.JitterMs + 1) : 0;
        var total = baseDelay + jitter;
        if (total > 0)
        {
            await Task.Delay(total, cancellationToken).ConfigureAwait(false);
        }
    }

    public bool ShouldInjectNak()
    {
        var count = Interlocked.Increment(ref _commandCounter);
        if (_options.NakEveryNCommands > 0 && count % _options.NakEveryNCommands == 0)
        {
            return true;
        }

        if (_options.NakProbability > 0 && Random.Shared.NextDouble() < _options.NakProbability)
        {
            return true;
        }

        return false;
    }

    public async Task WritePayloadAsync(Stream stream, ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);

        var chunkSize = _options.FragmentWriteSize;
        if (chunkSize <= 0 || payload.Length <= chunkSize)
        {
            await stream.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        var offset = 0;
        while (offset < payload.Length)
        {
            var length = Math.Min(chunkSize, payload.Length - offset);
            await stream.WriteAsync(payload.Slice(offset, length), cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            offset += length;

            if (offset < payload.Length)
            {
                if (_options.FragmentDelayMs > 0)
                {
                    await Task.Delay(_options.FragmentDelayMs, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await Task.Yield();
                }
            }
        }
    }
}
