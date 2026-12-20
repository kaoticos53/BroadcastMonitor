using System.Net.Sockets;
using Broadcast.Core;

namespace Broadcast.Transports;

public sealed class TcpTransport : TransportBase
{
    private readonly TcpTransportOptions _options;
    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);
    private TcpClient? _client;
    private NetworkStream? _stream;

    public TcpTransport(TcpTransportOptions options, TimeProvider? timeProvider = null)
        : base(options, timeProvider)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Host);
        if (options.Port is < 1 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Port must be between 1 and 65535.");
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
                connectAction: async ct =>
                {
                    var client = new TcpClient();
                    using var timeoutCts = CreateTimeoutTokenSource(_options.ConnectTimeout, ct);

                    try
                    {
                        await client.ConnectAsync(_options.Host, _options.Port, timeoutCts.Token).ConfigureAwait(false);
                        _client = client;
                        _stream = client.GetStream();
                    }
                    catch (OperationCanceledException ex) when (!ct.IsCancellationRequested && timeoutCts.IsCancellationRequested)
                    {
                        client.Dispose();
                        throw new TimeoutException($"TCP connection to {_options.Host}:{_options.Port} timed out after {_options.ConnectTimeout}.", ex);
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

        var stream = _stream ?? throw new InvalidOperationException("TCP stream is not available.");
        using var timeoutCts = CreateTimeoutTokenSource(_options.WriteTimeout, cancellationToken);

        try
        {
            await stream.WriteAsync(payload, timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested && timeoutCts.IsCancellationRequested)
        {
            throw new TimeoutException($"TCP write timed out after {_options.WriteTimeout}.", ex);
        }
        catch (IOException)
        {
            SetState(ConnectionState.Faulted);
            throw;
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

        var stream = _stream ?? throw new InvalidOperationException("TCP stream is not available.");
        using var timeoutCts = CreateTimeoutTokenSource(_options.ReadTimeout, cancellationToken);

        try
        {
            var bytesRead = await stream.ReadAsync(buffer, timeoutCts.Token).ConfigureAwait(false);
            if (bytesRead == 0)
            {
                SetState(ConnectionState.Disconnected);
            }

            return bytesRead;
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested && timeoutCts.IsCancellationRequested)
        {
            throw new TimeoutException($"TCP read timed out after {_options.ReadTimeout}.", ex);
        }
        catch (IOException)
        {
            SetState(ConnectionState.Faulted);
            throw;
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
        _stream?.Dispose();
        _stream = null;
        _client?.Dispose();
        _client = null;
    }
}
