using System.IO.Ports;
using Broadcast.Core;

namespace Broadcast.Transports;

public sealed class SerialTransport : TransportBase
{
    private readonly SerialTransportOptions _options;
    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);
    private SerialPort? _serialPort;

    public SerialTransport(SerialTransportOptions options, TimeProvider? timeProvider = null)
        : base(options, timeProvider)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(options.PortName);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.BaudRate);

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

                    var port = new SerialPort(
                        _options.PortName,
                        _options.BaudRate,
                        _options.Parity,
                        _options.DataBits,
                        _options.StopBits)
                    {
                        ReadTimeout = Math.Max(1, (int)_options.ReadTimeout.TotalMilliseconds),
                        WriteTimeout = Math.Max(1, (int)_options.WriteTimeout.TotalMilliseconds)
                    };

                    try
                    {
                        port.Open();
                        _serialPort = port;
                        return Task.CompletedTask;
                    }
                    catch
                    {
                        port.Dispose();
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

        var port = _serialPort ?? throw new InvalidOperationException("Serial port is not open.");
        using var timeoutCts = CreateTimeoutTokenSource(_options.WriteTimeout, cancellationToken);

        try
        {
            await port.BaseStream.WriteAsync(payload, timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested && timeoutCts.IsCancellationRequested)
        {
            throw new TimeoutException($"Serial write timed out after {_options.WriteTimeout}.", ex);
        }
        catch (IOException)
        {
            SetState(ConnectionState.Faulted);
            throw;
        }
    }

    public override async ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        EnsureConnected();

        var port = _serialPort ?? throw new InvalidOperationException("Serial port is not open.");
        using var timeoutCts = CreateTimeoutTokenSource(_options.ReadTimeout, cancellationToken);

        try
        {
            return await port.BaseStream.ReadAsync(buffer, timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested && timeoutCts.IsCancellationRequested)
        {
            throw new TimeoutException($"Serial read timed out after {_options.ReadTimeout}.", ex);
        }
        catch (IOException)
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
        if (_serialPort is not null)
        {
            if (_serialPort.IsOpen)
            {
                _serialPort.Close();
            }

            _serialPort.Dispose();
            _serialPort = null;
        }
    }
}
