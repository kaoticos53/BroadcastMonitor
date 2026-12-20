using System.Net.Sockets;
using Broadcast.Core;

namespace Broadcast.Transports;

public sealed class UdpTransport : TransportBase
{
    private readonly UdpTransportOptions _options;
    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);
    private UdpClient? _client;

    public UdpTransport(UdpTransportOptions options, TimeProvider? timeProvider = null)
        : base(options, timeProvider)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(options.RemoteHost);
        if (options.RemotePort is < 1 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "RemotePort must be between 1 and 65535.");
        }

        if (options.LocalPort is < 0 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "LocalPort must be between 0 and 65535.");
        }

        _options = options;
    }

    public override async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        await _lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            CleanupResources();

            await BackoffPolicy.ExecuteWithRetryAsync(
                connectAction: ct =>
                {
                    ct.ThrowIfCancellationRequested();
                    var client = new UdpClient(_options.LocalPort);
                    try
                    {
                        client.Connect(_options.RemoteHost, _options.RemotePort);
                        _client = client;
                        return Task.CompletedTask;
                    }
                    catch
                    {
                        client.Dispose();
                        throw;
                    }
                },
                onStateChanged: SetState,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public override async Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        await _lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            CleanupResources();
            SetState(ConnectionState.Disconnected);
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public override async ValueTask SendAsync(ReadOnlyMemory<byte> payload, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        EnsureConnected();

        var client = _client ?? throw new InvalidOperationException("UDP client is not available.");
        using var timeoutCts = CreateTimeoutTokenSource(_options.WriteTimeout, cancellationToken);

        try
        {
            await client.SendAsync(payload, timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested && timeoutCts.IsCancellationRequested)
        {
            throw new TimeoutException($"UDP write timed out after {_options.WriteTimeout}.", ex);
        }
        catch (SocketException)
        {
            SetState(ConnectionState.Faulted);
            throw;
        }
    }

    public override async ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        EnsureConnected();

        var client = _client ?? throw new InvalidOperationException("UDP client is not available.");
        using var timeoutCts = CreateTimeoutTokenSource(_options.ReadTimeout, cancellationToken);

        try
        {
            var result = await client.ReceiveAsync(timeoutCts.Token).ConfigureAwait(false);
            if (buffer.Length < result.Buffer.Length)
            {
                throw new ArgumentException(
                    $"Receive buffer length ({buffer.Length}) is smaller than UDP datagram length ({result.Buffer.Length}).",
                    nameof(buffer));
            }

            result.Buffer.CopyTo(buffer);
            return result.Buffer.Length;
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested && timeoutCts.IsCancellationRequested)
        {
            throw new TimeoutException($"UDP read timed out after {_options.ReadTimeout}.", ex);
        }
        catch (SocketException)
        {
            SetState(ConnectionState.Faulted);
            throw;
        }
    }

    protected override async ValueTask DisposeCoreAsync()
    {
        await _lifecycleLock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            CleanupResources();
        }
        finally
        {
            _lifecycleLock.Release();
            _lifecycleLock.Dispose();
        }
    }

    private void CleanupResources()
    {
        _client?.Dispose();
        _client = null;
    }
}
