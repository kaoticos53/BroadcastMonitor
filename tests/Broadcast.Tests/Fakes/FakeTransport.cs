using System.Collections.Concurrent;
using System.Threading.Channels;
using Broadcast.Contracts;
using Broadcast.Core;

namespace Broadcast.Tests.Fakes;

public sealed class FakeTransport : ITransport
{
    private readonly Channel<byte[]> _incoming = Channel.CreateUnbounded<byte[]>();
    private readonly ConcurrentQueue<byte[]> _sent = new();
    private readonly SemaphoreSlim _sentSignal = new(0);
    private byte[]? _currentChunk;
    private int _currentOffset;
    private ConnectionState _state = ConnectionState.Disconnected;

    public ConnectionState State => _state;

    public event EventHandler<ConnectionState>? StateChanged;

    public IReadOnlyList<byte[]> SentPayloads => _sent.ToArray();

    public Func<byte[], CancellationToken, Task>? OnSendAsync { get; set; }

    public Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        SetState(ConnectionState.Connecting);
        SetState(ConnectionState.Connected);
        return Task.CompletedTask;
    }

    public Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        SetState(ConnectionState.Disconnected);
        return Task.CompletedTask;
    }

    public void EnqueueIncoming(byte[] bytes)
    {
        _incoming.Writer.TryWrite(bytes);
    }

    public void SetState(ConnectionState newState)
    {
        if (_state == newState)
        {
            return;
        }

        _state = newState;
        StateChanged?.Invoke(this, newState);
    }

    public async ValueTask SendAsync(ReadOnlyMemory<byte> payload, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var copy = payload.ToArray();
        _sent.Enqueue(copy);
        _sentSignal.Release();

        if (OnSendAsync is not null)
        {
            await OnSendAsync(copy, cancellationToken).ConfigureAwait(false);
        }
    }

    public async ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (_currentChunk is null || _currentOffset >= _currentChunk.Length)
        {
            _currentChunk = await _incoming.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            _currentOffset = 0;
        }

        var remaining = _currentChunk.Length - _currentOffset;
        var toCopy = Math.Min(remaining, buffer.Length);
        _currentChunk.AsSpan(_currentOffset, toCopy).CopyTo(buffer.Span);
        _currentOffset += toCopy;
        return toCopy;
    }

    public async Task<byte[]> WaitForSentAsync(TimeSpan timeout)
    {
        if (!await _sentSignal.WaitAsync(timeout).ConfigureAwait(false))
        {
            throw new TimeoutException("Timed out waiting for FakeTransport to send data.");
        }

        return _sent.Last();
    }

    public ValueTask DisposeAsync()
    {
        _incoming.Writer.TryComplete();
        _sentSignal.Dispose();
        SetState(ConnectionState.Disconnected);
        return ValueTask.CompletedTask;
    }
}
