using Broadcast.Simulators.Profiles;

namespace Broadcast.Simulators;

public sealed record FaultInjectorSnapshot(
    int ExtraLatencyMs,
    bool ForceNak,
    bool TimeoutNoAck,
    int PacketLossPercent);

public sealed class FaultInjector(FaultInjectionOptions? options = null)
{
    private readonly FaultInjectionOptions _options = options ?? new FaultInjectionOptions();
    private int _commandCounter;
    private int _extraLatencyMs;
    private int _forceNak;
    private int _timeoutNoAck;
    private int _packetLossPercent;

    public FaultInjectionOptions Options => _options;

    public int ExtraLatencyMs => Volatile.Read(ref _extraLatencyMs);

    public bool ForceNak => Volatile.Read(ref _forceNak) != 0;

    public bool TimeoutNoAck => Volatile.Read(ref _timeoutNoAck) != 0;

    public int PacketLossPercent => Volatile.Read(ref _packetLossPercent);

    public int SetExtraLatency(int latencyMs)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(latencyMs);
        Interlocked.Exchange(ref _extraLatencyMs, latencyMs);
        return latencyMs;
    }

    public bool SetForceNak(bool enabled)
    {
        Interlocked.Exchange(ref _forceNak, enabled ? 1 : 0);
        return enabled;
    }

    public bool SetTimeoutNoAck(bool enabled)
    {
        Interlocked.Exchange(ref _timeoutNoAck, enabled ? 1 : 0);
        return enabled;
    }

    public int SetPacketLossPercent(int percent)
    {
        var clamped = Math.Clamp(percent, 0, 100);
        Interlocked.Exchange(ref _packetLossPercent, clamped);
        return clamped;
    }

    public void ClearRuntimeFaults()
    {
        Interlocked.Exchange(ref _extraLatencyMs, 0);
        Interlocked.Exchange(ref _forceNak, 0);
        Interlocked.Exchange(ref _timeoutNoAck, 0);
        Interlocked.Exchange(ref _packetLossPercent, 0);
    }

    public FaultInjectorSnapshot GetSnapshot() => new(
        ExtraLatencyMs: ExtraLatencyMs,
        ForceNak: ForceNak,
        TimeoutNoAck: TimeoutNoAck,
        PacketLossPercent: PacketLossPercent);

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
        if (ForceNak)
        {
            return true;
        }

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

    public bool ShouldDropPacket(Random? rng = null)
    {
        var percent = Volatile.Read(ref _packetLossPercent);
        if (percent <= 0)
        {
            return false;
        }

        if (percent >= 100)
        {
            return true;
        }

        var sample = (rng ?? Random.Shared).Next(0, 100);
        return sample < percent;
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
