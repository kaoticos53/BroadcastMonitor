using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Broadcast.Protocols.Videohub;
using Broadcast.Simulators.Profiles;

namespace Broadcast.Simulators;

public sealed class VideohubTcpSimulator : IAsyncDisposable
{
    private readonly IPAddress _bindAddress;
    private readonly string _modelName;
    private readonly int _inputCount;
    private readonly int _outputCount;
    private readonly int _monitoringOutputs;
    private readonly int _serialPorts;
    private readonly VideohubCodec _codec = new();

    private readonly object _stateLock = new();
    private readonly Dictionary<int, string> _inputLabels = new();
    private readonly Dictionary<int, string> _outputLabels = new();
    private readonly Dictionary<int, int> _routing = new();
    private readonly Dictionary<int, VideohubLockState> _locks = new();
    private readonly Dictionary<int, string> _inputStatuses = new();
    private readonly ConcurrentDictionary<Guid, ClientSession> _clients = new();

    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);
    private int _boundPort;
    private TcpListener? _listener;
    private CancellationTokenSource? _acceptCts;
    private Task? _acceptTask;
    private int _disposed;

    public VideohubTcpSimulator(
        int port = VideohubConstants.DefaultPort,
        int inputCount = 8,
        int outputCount = 8,
        IPAddress? bindAddress = null)
        : this(
            new VideohubProfileOptions
            {
                ModelName = $"Simulated Videohub {inputCount}x{outputCount}",
                VideoInputs = inputCount,
                VideoOutputs = outputCount
            },
            port,
            bindAddress)
    {
    }

    public VideohubTcpSimulator(
        VideohubProfileOptions options,
        int port = VideohubConstants.DefaultPort,
        IPAddress? bindAddress = null,
        FaultInjectionOptions? faults = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (port is < 0 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port), "Port must be between 0 and 65535.");
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.VideoInputs);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.VideoOutputs);

        _boundPort = port;
        Faults = new FaultInjector(faults);
        _modelName = string.IsNullOrWhiteSpace(options.ModelName)
            ? $"Simulated Videohub {options.VideoInputs}x{options.VideoOutputs}"
            : options.ModelName;
        _inputCount = options.VideoInputs;
        _outputCount = options.VideoOutputs;
        _monitoringOutputs = Math.Max(0, options.MonitoringOutputs);
        _serialPorts = Math.Max(0, options.SerialPorts);
        _bindAddress = bindAddress ?? IPAddress.Loopback;

        for (var i = 0; i < _inputCount; i++)
        {
            _inputLabels[i] = options.InputLabels is not null && options.InputLabels.TryGetValue(i, out var custom)
                ? custom
                : $"Input {i + 1}";

            if (options.InputStatuses is not null && options.InputStatuses.TryGetValue(i, out var status))
            {
                _inputStatuses[i] = status;
            }
        }

        var lockedSet = options.LockedOutputs is not null
            ? new HashSet<int>(options.LockedOutputs)
            : [];

        for (var i = 0; i < _outputCount; i++)
        {
            _outputLabels[i] = options.OutputLabels is not null && options.OutputLabels.TryGetValue(i, out var custom)
                ? custom
                : $"Output {i + 1}";
            _routing[i] = i % _inputCount;
            _locks[i] = lockedSet.Contains(i) ? VideohubLockState.Locked : VideohubLockState.Unlocked;
        }
    }

    public FaultInjector Faults { get; }

    public int Port => Volatile.Read(ref _boundPort);

    public async Task<string> ToggleInputSignalLossAsync(int inputIndex = 0, CancellationToken cancellationToken = default)
    {
        if (inputIndex < 0 || inputIndex >= _inputCount)
        {
            throw new ArgumentOutOfRangeException(nameof(inputIndex), $"Input index must be between 0 and {_inputCount - 1}.");
        }

        string nextStatus;
        lock (_stateLock)
        {
            var current = _inputStatuses.GetValueOrDefault(inputIndex, "BNC");
            nextStatus = string.Equals(current, "None", StringComparison.OrdinalIgnoreCase) ? "BNC" : "None";
            _inputStatuses[inputIndex] = nextStatus;
        }

        await BroadcastMessageAsync(
                new VideohubStatusMessage(VideohubStatusSection.VideoInput, new Dictionary<int, string> { [inputIndex] = nextStatus }),
                cancellationToken)
            .ConfigureAwait(false);

        return nextStatus;
    }

    public async Task SetInputStatusAsync(int inputIndex, string status, CancellationToken cancellationToken = default)
    {
        if (inputIndex < 0 || inputIndex >= _inputCount)
        {
            throw new ArgumentOutOfRangeException(nameof(inputIndex), $"Input index must be between 0 and {_inputCount - 1}.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(status);
        lock (_stateLock)
        {
            _inputStatuses[inputIndex] = status;
        }

        await BroadcastMessageAsync(
                new VideohubStatusMessage(VideohubStatusSection.VideoInput, new Dictionary<int, string> { [inputIndex] = status }),
                cancellationToken)
            .ConfigureAwait(false);
    }

    public bool IsListening => _listener is not null;

    public int ConnectedClientCount => _clients.Count;

    public IReadOnlyDictionary<int, int> GetRoutingSnapshot()
    {
        lock (_stateLock)
        {
            return new Dictionary<int, int>(_routing);
        }
    }

    public async Task StartListeningAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);

        await _lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_listener is not null)
            {
                return;
            }

            var listener = new TcpListener(_bindAddress, _boundPort);
            listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            listener.Start();

            var assignedPort = ((IPEndPoint)listener.LocalEndpoint).Port;
            Volatile.Write(ref _boundPort, assignedPort);

            var acceptCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _listener = listener;
            _acceptCts = acceptCts;
            _acceptTask = AcceptLoopAsync(listener, acceptCts.Token);
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public async Task StopListeningAndDropClientsAsync()
    {
        TcpListener? listener;
        CancellationTokenSource? acceptCts;
        Task? acceptTask;

        await _lifecycleLock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            listener = _listener;
            acceptCts = _acceptCts;
            acceptTask = _acceptTask;
            _listener = null;
            _acceptCts = null;
            _acceptTask = null;
        }
        finally
        {
            _lifecycleLock.Release();
        }

        if (acceptCts is not null)
        {
            await acceptCts.CancelAsync().ConfigureAwait(false);
        }

        try
        {
            listener?.Stop();
        }
        catch (SocketException)
        {
            // Ignore shutdown errors.
        }

        var sessions = new List<ClientSession>();
        foreach (var (id, _) in _clients)
        {
            if (_clients.TryRemove(id, out var session))
            {
                sessions.Add(session);
            }
        }

        foreach (var session in sessions)
        {
            await session.DisposeAsync().ConfigureAwait(false);
        }

        if (acceptTask is not null)
        {
            try
            {
                await acceptTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected.
            }
        }

        acceptCts?.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await StopListeningAndDropClientsAsync().ConfigureAwait(false);
        _lifecycleLock.Dispose();
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (SocketException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            client.NoDelay = true;
            var session = new ClientSession(Guid.NewGuid(), client, Faults);
            _clients[session.Id] = session;

            _ = HandleClientAsync(session, cancellationToken);
        }
    }

    private async Task HandleClientAsync(ClientSession session, CancellationToken cancellationToken)
    {
        var receiveBuffer = new byte[4096];
        using var pending = new MemoryStream();

        try
        {
            await SendInitialDumpAsync(session, cancellationToken).ConfigureAwait(false);

            while (!cancellationToken.IsCancellationRequested)
            {
                var read = await session.Stream.ReadAsync(receiveBuffer, cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                pending.Write(receiveBuffer, 0, read);
                var currentBytes = pending.ToArray();
                ReadOnlyMemory<byte> slice = currentBytes;

                while (_codec.TryDecode(ref slice, out var message))
                {
                    if (message is not null)
                    {
                        await ProcessClientMessageAsync(session, message, cancellationToken).ConfigureAwait(false);
                    }
                }

                pending.SetLength(0);
                if (!slice.IsEmpty)
                {
                    pending.Write(slice.Span);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on drop/shutdown.
        }
        catch (IOException)
        {
            // Client disconnected.
        }
        catch (SocketException)
        {
            // Client disconnected.
        }
        catch (ObjectDisposedException)
        {
            // Session disposed during forced drop.
        }
        finally
        {
            if (_clients.TryRemove(session.Id, out var removed))
            {
                await removed.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private async Task SendInitialDumpAsync(ClientSession session, CancellationToken cancellationToken)
    {
        List<VideohubMessage> dump;
        lock (_stateLock)
        {
            dump =
            [
                new VideohubUnknownBlockMessage("PROTOCOL PREAMBLE", ["Version: 2.3"]),
                new VideohubDeviceInfoMessage(
                    ModelName: _modelName,
                    VideoInputs: _inputCount,
                    VideoOutputs: _outputCount,
                    VideoMonitoringOutputs: _monitoringOutputs,
                    SerialPorts: _serialPorts,
                    Attributes: new Dictionary<string, string>
                    {
                        ["Device present"] = "true",
                        ["Model name"] = _modelName,
                        ["Video inputs"] = _inputCount.ToString(),
                        ["Video outputs"] = _outputCount.ToString()
                    }),
                new VideohubLabelsMessage(VideohubLabelSection.Input, new Dictionary<int, string>(_inputLabels)),
                new VideohubLabelsMessage(VideohubLabelSection.Output, new Dictionary<int, string>(_outputLabels)),
                new VideohubRoutingMessage(VideohubRoutingSection.VideoOutput, new Dictionary<int, int>(_routing)),
                new VideohubLocksMessage(VideohubLockSection.VideoOutput, new Dictionary<int, VideohubLockState>(_locks))
            ];

            if (_inputStatuses.Count > 0)
            {
                dump.Add(new VideohubStatusMessage(VideohubStatusSection.VideoInput, new Dictionary<int, string>(_inputStatuses)));
            }

            dump.Add(new VideohubUnknownBlockMessage("END PRELUDE", Array.Empty<string>()));
        }

        using var ms = new MemoryStream();
        foreach (var msg in dump)
        {
            ms.Write(_codec.Encode(msg).Span);
        }

        await session.SendAsync(ms.ToArray(), cancellationToken).ConfigureAwait(false);
    }

    private async Task ProcessClientMessageAsync(
        ClientSession session,
        VideohubMessage message,
        CancellationToken cancellationToken)
    {
        switch (message)
        {
            case VideohubPingMessage:
                await Faults.ApplyResponseDelayAsync(cancellationToken).ConfigureAwait(false);
                await SendMessageAsync(session, new VideohubAckMessage(), cancellationToken).ConfigureAwait(false);
                break;

            case VideohubRoutingMessage routing when routing.Section == VideohubRoutingSection.VideoOutput:
            {
                await Faults.ApplyResponseDelayAsync(cancellationToken).ConfigureAwait(false);
                if (Faults.ShouldInjectNak())
                {
                    await SendMessageAsync(session, new VideohubNakMessage(), cancellationToken).ConfigureAwait(false);
                    return;
                }

                var applied = new Dictionary<int, int>();
                var valid = true;

                lock (_stateLock)
                {
                    foreach (var (dest, src) in routing.Routes)
                    {
                        if (dest < 0 || dest >= _outputCount || src < 0 || src >= _inputCount)
                        {
                            valid = false;
                            break;
                        }

                        if (_locks.TryGetValue(dest, out var lockState) && lockState is VideohubLockState.Locked or VideohubLockState.Owned)
                        {
                            valid = false;
                            break;
                        }
                    }

                    if (valid)
                    {
                        foreach (var (dest, src) in routing.Routes)
                        {
                            _routing[dest] = src;
                            applied[dest] = src;
                        }
                    }
                }

                if (!valid)
                {
                    await SendMessageAsync(session, new VideohubNakMessage(), cancellationToken).ConfigureAwait(false);
                    return;
                }

                var routingBytes = _codec.Encode(new VideohubRoutingMessage(VideohubRoutingSection.VideoOutput, applied));
                var ackBytes = _codec.Encode(new VideohubAckMessage());
                var combined = new byte[routingBytes.Length + ackBytes.Length];
                routingBytes.Span.CopyTo(combined);
                ackBytes.Span.CopyTo(combined.AsSpan(routingBytes.Length));

                await session.SendAsync(combined, cancellationToken).ConfigureAwait(false);
                foreach (var (id, other) in _clients)
                {
                    if (id == session.Id) continue;
                    try
                    {
                        await other.SendAsync(routingBytes, cancellationToken).ConfigureAwait(false);
                    }
                    catch
                    {
                        if (_clients.TryRemove(id, out _))
                        {
                            await other.DisposeAsync().ConfigureAwait(false);
                        }
                    }
                }
                break;
            }

            case VideohubLocksMessage locks when locks.Section == VideohubLockSection.VideoOutput:
            {
                await Faults.ApplyResponseDelayAsync(cancellationToken).ConfigureAwait(false);
                if (Faults.ShouldInjectNak())
                {
                    await SendMessageAsync(session, new VideohubNakMessage(), cancellationToken).ConfigureAwait(false);
                    return;
                }

                var applied = new Dictionary<int, VideohubLockState>();
                lock (_stateLock)
                {
                    foreach (var (dest, state) in locks.Locks)
                    {
                        if (dest < 0 || dest >= _outputCount)
                        {
                            continue;
                        }

                        var normalized = state == VideohubLockState.ForceUnlock ? VideohubLockState.Unlocked : state;
                        _locks[dest] = normalized;
                        applied[dest] = normalized;
                    }
                }

                await SendMessageAsync(session, new VideohubAckMessage(), cancellationToken).ConfigureAwait(false);
                if (applied.Count > 0)
                {
                    await BroadcastMessageAsync(new VideohubLocksMessage(VideohubLockSection.VideoOutput, applied), cancellationToken)
                        .ConfigureAwait(false);
                }
                break;
            }

            case VideohubLabelsMessage labels when labels.Section is VideohubLabelSection.Input or VideohubLabelSection.Output:
            {
                await Faults.ApplyResponseDelayAsync(cancellationToken).ConfigureAwait(false);
                if (Faults.ShouldInjectNak())
                {
                    await SendMessageAsync(session, new VideohubNakMessage(), cancellationToken).ConfigureAwait(false);
                    return;
                }

                var applied = new Dictionary<int, string>();
                lock (_stateLock)
                {
                    var target = labels.Section == VideohubLabelSection.Input ? _inputLabels : _outputLabels;
                    var max = labels.Section == VideohubLabelSection.Input ? _inputCount : _outputCount;
                    foreach (var (idx, label) in labels.Labels)
                    {
                        if (idx >= 0 && idx < max)
                        {
                            target[idx] = label;
                            applied[idx] = label;
                        }
                    }
                }

                await SendMessageAsync(session, new VideohubAckMessage(), cancellationToken).ConfigureAwait(false);
                if (applied.Count > 0)
                {
                    await BroadcastMessageAsync(new VideohubLabelsMessage(labels.Section, applied), cancellationToken)
                        .ConfigureAwait(false);
                }
                break;
            }

            default:
                await SendMessageAsync(session, new VideohubNakMessage(), cancellationToken).ConfigureAwait(false);
                break;
        }
    }

    private Task SendMessageAsync(ClientSession session, VideohubMessage message, CancellationToken cancellationToken)
    {
        var bytes = _codec.Encode(message);
        return session.SendAsync(bytes, cancellationToken);
    }

    private async Task BroadcastMessageAsync(VideohubMessage message, CancellationToken cancellationToken)
    {
        var bytes = _codec.Encode(message);
        var sessions = _clients.Values.ToArray();

        foreach (var client in sessions)
        {
            try
            {
                await client.SendAsync(bytes, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                if (_clients.TryRemove(client.Id, out var removed))
                {
                    await removed.DisposeAsync().ConfigureAwait(false);
                }
            }
        }
    }

    private sealed class ClientSession(Guid id, TcpClient client, FaultInjector faults) : IAsyncDisposable
    {
        private readonly SemaphoreSlim _writeLock = new(1, 1);
        private int _disposed;

        public Guid Id { get; } = id;
        public TcpClient Client { get; } = client;
        public NetworkStream Stream { get; } = client.GetStream();

        public async Task SendAsync(ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
        {
            await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await faults.WritePayloadAsync(Stream, payload, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _writeLock.Release();
            }
        }

        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return ValueTask.CompletedTask;
            }

            try
            {
                Stream.Dispose();
                Client.Dispose();
            }
            catch
            {
                // Ignore cleanup exceptions.
            }

            _writeLock.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
