using Broadcast.Contracts;
using Broadcast.Core;

namespace Broadcast.Transports;

public abstract class TransportBase : ITransport
{
    private int _state = (int)ConnectionState.Disconnected;
    private int _disposed;

    protected TransportBase(TransportOptions options, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (options.ConnectTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "ConnectTimeout must be greater than zero.");
        }

        if (options.ReadTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "ReadTimeout must be greater than zero.");
        }

        if (options.WriteTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "WriteTimeout must be greater than zero.");
        }

        Options = options;
        BackoffPolicy = new ExponentialBackoffPolicy(options.ReconnectPolicy, timeProvider);
    }

    protected TransportOptions Options { get; }
    protected ExponentialBackoffPolicy BackoffPolicy { get; }
    protected bool IsDisposed => Volatile.Read(ref _disposed) == 1;

    public ConnectionState State => (ConnectionState)Volatile.Read(ref _state);

    public event EventHandler<ConnectionState>? StateChanged;

    public abstract Task ConnectAsync(CancellationToken cancellationToken = default);
    public abstract Task DisconnectAsync(CancellationToken cancellationToken = default);
    public abstract ValueTask SendAsync(ReadOnlyMemory<byte> payload, CancellationToken cancellationToken = default);
    public abstract ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken cancellationToken = default);

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await DisposeCoreAsync().ConfigureAwait(false);
        SetState(ConnectionState.Disconnected);
        GC.SuppressFinalize(this);
    }

    protected virtual ValueTask DisposeCoreAsync() => DisconnectAsync(CancellationToken.None) is var task
        ? new ValueTask(task)
        : ValueTask.CompletedTask;

    protected void SetState(ConnectionState newState)
    {
        var previous = (ConnectionState)Interlocked.Exchange(ref _state, (int)newState);
        if (previous != newState)
        {
            StateChanged?.Invoke(this, newState);
        }
    }

    protected void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
    }

    protected void EnsureConnected()
    {
        if (State != ConnectionState.Connected)
        {
            throw new InvalidOperationException($"Transport '{GetType().Name}' is not connected (current state: {State}).");
        }
    }

    protected static CancellationTokenSource CreateTimeoutTokenSource(TimeSpan timeout, CancellationToken callerToken)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(callerToken);
        cts.CancelAfter(timeout);
        return cts;
    }
}
