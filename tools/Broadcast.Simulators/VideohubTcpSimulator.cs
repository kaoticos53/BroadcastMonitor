using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Broadcast.Core;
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
    private readonly Dictionary<int, string> _monitoringLabels = new();
    private readonly Dictionary<int, string> _serialLabels = new();
    private readonly Dictionary<int, int> _routing = new();
    private readonly Dictionary<int, int> _monitoringRouting = new();
    private readonly Dictionary<int, int> _serialRouting = new();
    private readonly Dictionary<int, Guid?> _lockOwners = new();
    private readonly Dictionary<int, Guid?> _monitoringLockOwners = new();
    private readonly Dictionary<int, Guid?> _serialLockOwners = new();
    private readonly Dictionary<int, string> _inputStatuses = new();
    private readonly Dictionary<int, string> _outputStatuses = new();
    private readonly Dictionary<int, SerialPortDirection> _serialDirections = new();
    private readonly Dictionary<int, bool> _outputTakeModes = new();
    private bool _takeMode;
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
        _takeMode = options.TakeMode;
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
            _lockOwners[i] = lockedSet.Contains(i) ? Guid.Empty : null;
            _outputStatuses[i] = options.OutputStatuses is not null && options.OutputStatuses.TryGetValue(i, out var outStatus)
                ? outStatus
                : "BNC";
        }

        for (var i = 0; i < _monitoringOutputs; i++)
        {
            _monitoringLabels[i] = $"Monitor {i + 1}";
            _monitoringRouting[i] = i % _inputCount;
            _monitoringLockOwners[i] = null;
        }

        for (var i = 0; i < _serialPorts; i++)
        {
            _serialLabels[i] = $"Serial {i + 1}";
            _serialRouting[i] = i;
            _serialLockOwners[i] = null;
            _serialDirections[i] = options.SerialPortDirections is not null && options.SerialPortDirections.TryGetValue(i, out var dir)
                ? dir
                : SerialPortDirection.Auto;
        }
    }

    public FaultInjector Faults { get; }

    public ProtocolWireLog WireLog { get; } = new();

    public IPAddress BindAddress => _bindAddress;

    public int Port => Volatile.Read(ref _boundPort);

    public object GetStateSnapshot()
    {
        lock (_stateLock)
        {
            return new
            {
                protocol = "Videohub",
                modelName = _modelName,
                videoInputs = _inputCount,
                videoOutputs = _outputCount,
                monitoringOutputs = _monitoringOutputs,
                serialPorts = _serialPorts,
                takeMode = _takeMode,
                routing = _routing.ToDictionary(kvp => kvp.Key.ToString(), kvp => kvp.Value),
                monitoringRouting = _monitoringRouting.ToDictionary(kvp => kvp.Key.ToString(), kvp => kvp.Value),
                serialRouting = _serialRouting.ToDictionary(kvp => kvp.Key.ToString(), kvp => kvp.Value),
                inputLabels = _inputLabels.ToDictionary(kvp => kvp.Key.ToString(), kvp => kvp.Value),
                outputLabels = _outputLabels.ToDictionary(kvp => kvp.Key.ToString(), kvp => kvp.Value),
                inputStatuses = _inputStatuses.ToDictionary(kvp => kvp.Key.ToString(), kvp => kvp.Value),
                outputStatuses = _outputStatuses.ToDictionary(kvp => kvp.Key.ToString(), kvp => kvp.Value),
                lockedOutputs = _lockOwners.Where(kvp => kvp.Value is not null).Select(kvp => kvp.Key).OrderBy(x => x).ToArray(),
                lockOwners = _lockOwners
                    .Where(kvp => kvp.Value is not null)
                    .ToDictionary(kvp => kvp.Key.ToString(), kvp => kvp.Value == Guid.Empty ? "external" : kvp.Value!.Value.ToString("N")[..8]),
                clients = _clients.Values.Select(c => new { id = c.Id.ToString("N")[..8], remote = c.RemoteEndPoint }).ToArray(),
                faults = Faults.GetSnapshot()
            };
        }
    }

    public async Task FrontPanelRouteAsync(int destination, int source, CancellationToken cancellationToken = default)
    {
        if (destination < 0 || destination >= _outputCount)
        {
            throw new ArgumentOutOfRangeException(nameof(destination), $"Destination index must be between 0 and {_outputCount - 1}.");
        }

        if (source < 0 || source >= _inputCount)
        {
            throw new ArgumentOutOfRangeException(nameof(source), $"Source index must be between 0 and {_inputCount - 1}.");
        }

        lock (_stateLock)
        {
            _routing[destination] = source;
        }

        WireLog.Record("SYS", "front-panel", $"Front-panel take OUT {destination + 1} <- IN {source + 1}");
        await BroadcastMessageAsync(
                new VideohubRoutingMessage(VideohubRoutingSection.VideoOutput, new Dictionary<int, int> { [destination] = source }),
                cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task SetExternalLockAsync(int destination, bool locked, CancellationToken cancellationToken = default)
    {
        if (destination < 0 || destination >= _outputCount)
        {
            throw new ArgumentOutOfRangeException(nameof(destination), $"Destination index must be between 0 and {_outputCount - 1}.");
        }

        lock (_stateLock)
        {
            _lockOwners[destination] = locked ? Guid.Empty : null;
        }

        WireLog.Record("SYS", "external-panel", locked ? $"External lock OUT {destination + 1}" : $"External unlock OUT {destination + 1}");
        await BroadcastLockUpdateAsync(VideohubLockSection.VideoOutput, [destination], cancellationToken).ConfigureAwait(false);
    }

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
            WireLog.Record("SYS", session.RemoteEndPoint, "Client connected");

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
            var attrs = new Dictionary<string, string>
            {
                ["Device present"] = "true",
                ["Model name"] = _modelName,
                ["Video inputs"] = _inputCount.ToString(),
                ["Video outputs"] = _outputCount.ToString(),
                ["Video monitoring outputs"] = _monitoringOutputs.ToString(),
                ["Serial ports"] = _serialPorts.ToString()
            };

            dump =
            [
                new VideohubProtocolPreambleMessage("2.8"),
                new VideohubDeviceInfoMessage(
                    ModelName: _modelName,
                    VideoInputs: _inputCount,
                    VideoOutputs: _outputCount,
                    VideoMonitoringOutputs: _monitoringOutputs,
                    SerialPorts: _serialPorts,
                    Attributes: attrs),
                new VideohubConfigurationMessage(_takeMode, new Dictionary<int, bool>(_outputTakeModes)),
                new VideohubLabelsMessage(VideohubLabelSection.Input, new Dictionary<int, string>(_inputLabels)),
                new VideohubLabelsMessage(VideohubLabelSection.Output, new Dictionary<int, string>(_outputLabels)),
                new VideohubRoutingMessage(VideohubRoutingSection.VideoOutput, new Dictionary<int, int>(_routing)),
                new VideohubLocksMessage(VideohubLockSection.VideoOutput, BuildLocksForClientUnlocked(_lockOwners, session.Id))
            ];

            if (_monitoringOutputs > 0)
            {
                dump.Add(new VideohubLabelsMessage(VideohubLabelSection.MonitoringOutput, new Dictionary<int, string>(_monitoringLabels)));
                dump.Add(new VideohubRoutingMessage(VideohubRoutingSection.VideoMonitoringOutput, new Dictionary<int, int>(_monitoringRouting)));
                dump.Add(new VideohubLocksMessage(VideohubLockSection.MonitoringOutput, BuildLocksForClientUnlocked(_monitoringLockOwners, session.Id)));
            }

            if (_serialPorts > 0)
            {
                dump.Add(new VideohubLabelsMessage(VideohubLabelSection.SerialPort, new Dictionary<int, string>(_serialLabels)));
                dump.Add(new VideohubRoutingMessage(VideohubRoutingSection.SerialPort, new Dictionary<int, int>(_serialRouting)));
                dump.Add(new VideohubLocksMessage(VideohubLockSection.SerialPort, BuildLocksForClientUnlocked(_serialLockOwners, session.Id)));
                dump.Add(new VideohubSerialDirectionsMessage(new Dictionary<int, SerialPortDirection>(_serialDirections)));
            }

            if (_inputStatuses.Count > 0)
            {
                dump.Add(new VideohubStatusMessage(VideohubStatusSection.VideoInput, new Dictionary<int, string>(_inputStatuses)));
            }

            if (_outputStatuses.Count > 0)
            {
                dump.Add(new VideohubStatusMessage(VideohubStatusSection.VideoOutput, new Dictionary<int, string>(_outputStatuses)));
            }

            dump.Add(new VideohubEndPreludeMessage());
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
        var sw = Stopwatch.StartNew();
        var summary = DescribeMessage(message);
        WireLog.Record("RX", session.RemoteEndPoint, summary, ProtocolWireLog.FormatAsciiPreview(_codec.Encode(message).Span));

        await Faults.ApplyResponseDelayAsync(cancellationToken).ConfigureAwait(false);
        if (Faults.TimeoutNoAck)
        {
            WireLog.Record("FAULT", session.RemoteEndPoint, $"Timeout (no ACK) suppressed reply to {summary}", latencyMs: sw.Elapsed.TotalMilliseconds);
            return;
        }

        switch (message)
        {
            case VideohubPingMessage:
                if (Faults.ShouldInjectNak())
                {
                    WireLog.Record("FAULT", session.RemoteEndPoint, "Forced NAK on PING", latencyMs: sw.Elapsed.TotalMilliseconds);
                    await SendMessageAsync(session, new VideohubNakMessage(), cancellationToken).ConfigureAwait(false);
                    return;
                }
                await SendMessageAsync(session, new VideohubAckMessage(), cancellationToken).ConfigureAwait(false);
                WireLog.Record("TX", session.RemoteEndPoint, "ACK", "ACK\\n\\n", sw.Elapsed.TotalMilliseconds);
                break;

            case VideohubRoutingMessage routing:
            {
                if (Faults.ShouldInjectNak())
                {
                    WireLog.Record("FAULT", session.RemoteEndPoint, $"Forced NAK on {summary}", latencyMs: sw.Elapsed.TotalMilliseconds);
                    await SendMessageAsync(session, new VideohubNakMessage(), cancellationToken).ConfigureAwait(false);
                    return;
                }

                var applied = new Dictionary<int, int>();
                var valid = true;

                lock (_stateLock)
                {
                    var (routesDict, lockOwnersDict, maxDest, maxSrc) = routing.Section switch
                    {
                        VideohubRoutingSection.VideoOutput => (_routing, _lockOwners, _outputCount, _inputCount),
                        VideohubRoutingSection.VideoMonitoringOutput => (_monitoringRouting, _monitoringLockOwners, _monitoringOutputs, _inputCount),
                        VideohubRoutingSection.SerialPort => (_serialRouting, _serialLockOwners, _serialPorts, _serialPorts),
                        _ => throw new ArgumentOutOfRangeException(nameof(routing.Section), routing.Section, null)
                    };

                    foreach (var (dest, src) in routing.Routes)
                    {
                        if (dest < 0 || dest >= maxDest || src < 0 || src >= maxSrc)
                        {
                            valid = false;
                            break;
                        }

                        if (lockOwnersDict.TryGetValue(dest, out var owner) && owner is not null)
                        {
                            valid = false;
                            break;
                        }
                    }

                    if (valid)
                    {
                        foreach (var (dest, src) in routing.Routes)
                        {
                            routesDict[dest] = src;
                            applied[dest] = src;
                        }
                    }
                }

                if (!valid)
                {
                    await SendMessageAsync(session, new VideohubNakMessage(), cancellationToken).ConfigureAwait(false);
                    WireLog.Record("TX", session.RemoteEndPoint, "NAK (invalid or locked)", "NAK\\n\\n", sw.Elapsed.TotalMilliseconds);
                    return;
                }

                var routingBytes = _codec.Encode(new VideohubRoutingMessage(routing.Section, applied));
                var ackBytes = _codec.Encode(new VideohubAckMessage());
                var combined = new byte[routingBytes.Length + ackBytes.Length];
                routingBytes.Span.CopyTo(combined);
                ackBytes.Span.CopyTo(combined.AsSpan(routingBytes.Length));

                await session.SendAsync(combined, cancellationToken).ConfigureAwait(false);
                WireLog.Record("TX", session.RemoteEndPoint, $"ACK + {summary}", ProtocolWireLog.FormatAsciiPreview(combined), sw.Elapsed.TotalMilliseconds);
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

            case VideohubLocksMessage locks:
            {
                if (Faults.ShouldInjectNak())
                {
                    WireLog.Record("FAULT", session.RemoteEndPoint, $"Forced NAK on {summary}", latencyMs: sw.Elapsed.TotalMilliseconds);
                    await SendMessageAsync(session, new VideohubNakMessage(), cancellationToken).ConfigureAwait(false);
                    return;
                }

                var changedIndices = new List<int>();
                var valid = true;

                lock (_stateLock)
                {
                    var (lockOwnersDict, maxDest) = locks.Section switch
                    {
                        VideohubLockSection.VideoOutput => (_lockOwners, _outputCount),
                        VideohubLockSection.MonitoringOutput => (_monitoringLockOwners, _monitoringOutputs),
                        VideohubLockSection.SerialPort => (_serialLockOwners, _serialPorts),
                        _ => throw new ArgumentOutOfRangeException(nameof(locks.Section), locks.Section, null)
                    };

                    foreach (var (dest, requested) in locks.Locks)
                    {
                        if (dest < 0 || dest >= maxDest)
                        {
                            valid = false;
                            break;
                        }

                        var currentOwner = lockOwnersDict.GetValueOrDefault(dest);
                        if (requested == VideohubLockState.ForceUnlock)
                        {
                            continue;
                        }

                        if (requested == VideohubLockState.Unlocked && currentOwner is not null && currentOwner != session.Id)
                        {
                            valid = false;
                            break;
                        }

                        if (requested is VideohubLockState.Owned or VideohubLockState.Locked && currentOwner is not null && currentOwner != session.Id)
                        {
                            valid = false;
                            break;
                        }
                    }

                    if (valid)
                    {
                        foreach (var (dest, requested) in locks.Locks)
                        {
                            lockOwnersDict[dest] = requested switch
                            {
                                VideohubLockState.Unlocked or VideohubLockState.ForceUnlock => null,
                                VideohubLockState.Owned or VideohubLockState.Locked => session.Id,
                                _ => null
                            };
                            changedIndices.Add(dest);
                        }
                    }
                }

                if (!valid)
                {
                    await SendMessageAsync(session, new VideohubNakMessage(), cancellationToken).ConfigureAwait(false);
                    WireLog.Record("TX", session.RemoteEndPoint, "NAK (lock denied)", "NAK\\n\\n", sw.Elapsed.TotalMilliseconds);
                    return;
                }

                await SendMessageAsync(session, new VideohubAckMessage(), cancellationToken).ConfigureAwait(false);
                WireLog.Record("TX", session.RemoteEndPoint, "ACK", "ACK\\n\\n", sw.Elapsed.TotalMilliseconds);
                if (changedIndices.Count > 0)
                {
                    await BroadcastLockUpdateAsync(locks.Section, changedIndices, cancellationToken).ConfigureAwait(false);
                }
                break;
            }

            case VideohubLabelsMessage labels:
            {
                if (Faults.ShouldInjectNak())
                {
                    WireLog.Record("FAULT", session.RemoteEndPoint, $"Forced NAK on {summary}", latencyMs: sw.Elapsed.TotalMilliseconds);
                    await SendMessageAsync(session, new VideohubNakMessage(), cancellationToken).ConfigureAwait(false);
                    return;
                }

                var applied = new Dictionary<int, string>();
                var valid = true;
                lock (_stateLock)
                {
                    var (target, max) = labels.Section switch
                    {
                        VideohubLabelSection.Input => (_inputLabels, _inputCount),
                        VideohubLabelSection.Output => (_outputLabels, _outputCount),
                        VideohubLabelSection.MonitoringOutput => (_monitoringLabels, _monitoringOutputs),
                        VideohubLabelSection.SerialPort => (_serialLabels, _serialPorts),
                        _ => throw new ArgumentOutOfRangeException(nameof(labels.Section), labels.Section, null)
                    };

                    foreach (var (idx, label) in labels.Labels)
                    {
                        if (idx < 0 || idx >= max)
                        {
                            valid = false;
                            break;
                        }

                        target[idx] = label;
                        applied[idx] = label;
                    }
                }

                if (!valid)
                {
                    await SendMessageAsync(session, new VideohubNakMessage(), cancellationToken).ConfigureAwait(false);
                    WireLog.Record("TX", session.RemoteEndPoint, "NAK (label out of range)", "NAK\\n\\n", sw.Elapsed.TotalMilliseconds);
                    return;
                }

                await SendMessageAsync(session, new VideohubAckMessage(), cancellationToken).ConfigureAwait(false);
                WireLog.Record("TX", session.RemoteEndPoint, "ACK", "ACK\\n\\n", sw.Elapsed.TotalMilliseconds);
                if (applied.Count > 0)
                {
                    await BroadcastMessageAsync(new VideohubLabelsMessage(labels.Section, applied), cancellationToken)
                        .ConfigureAwait(false);
                }
                break;
            }

            case VideohubConfigurationMessage config:
            {
                if (Faults.ShouldInjectNak())
                {
                    WireLog.Record("FAULT", session.RemoteEndPoint, $"Forced NAK on {summary}", latencyMs: sw.Elapsed.TotalMilliseconds);
                    await SendMessageAsync(session, new VideohubNakMessage(), cancellationToken).ConfigureAwait(false);
                    return;
                }

                var valid = true;
                var appliedOutputs = new Dictionary<int, bool>();
                bool? appliedGlobal = null;

                lock (_stateLock)
                {
                    foreach (var (idx, _) in config.OutputTakeModes)
                    {
                        if (idx < 0 || idx >= _outputCount)
                        {
                            valid = false;
                            break;
                        }
                    }

                    if (valid)
                    {
                        if (config.GlobalTakeMode.HasValue)
                        {
                            _takeMode = config.GlobalTakeMode.Value;
                            appliedGlobal = _takeMode;
                        }

                        foreach (var (idx, enabled) in config.OutputTakeModes)
                        {
                            _outputTakeModes[idx] = enabled;
                            appliedOutputs[idx] = enabled;
                        }
                    }
                }

                if (!valid)
                {
                    await SendMessageAsync(session, new VideohubNakMessage(), cancellationToken).ConfigureAwait(false);
                    WireLog.Record("TX", session.RemoteEndPoint, "NAK (config invalid)", "NAK\\n\\n", sw.Elapsed.TotalMilliseconds);
                    return;
                }

                await SendMessageAsync(session, new VideohubAckMessage(), cancellationToken).ConfigureAwait(false);
                WireLog.Record("TX", session.RemoteEndPoint, "ACK", "ACK\\n\\n", sw.Elapsed.TotalMilliseconds);
                if (appliedGlobal.HasValue || appliedOutputs.Count > 0)
                {
                    await BroadcastMessageAsync(new VideohubConfigurationMessage(appliedGlobal, appliedOutputs), cancellationToken)
                        .ConfigureAwait(false);
                }
                break;
            }

            case VideohubSerialDirectionsMessage serialDirs:
            {
                if (Faults.ShouldInjectNak())
                {
                    WireLog.Record("FAULT", session.RemoteEndPoint, $"Forced NAK on {summary}", latencyMs: sw.Elapsed.TotalMilliseconds);
                    await SendMessageAsync(session, new VideohubNakMessage(), cancellationToken).ConfigureAwait(false);
                    return;
                }

                var valid = true;
                var applied = new Dictionary<int, SerialPortDirection>();
                lock (_stateLock)
                {
                    foreach (var (idx, _) in serialDirs.Directions)
                    {
                        if (idx < 0 || idx >= _serialPorts)
                        {
                            valid = false;
                            break;
                        }
                    }

                    if (valid)
                    {
                        foreach (var (idx, dir) in serialDirs.Directions)
                        {
                            _serialDirections[idx] = dir;
                            applied[idx] = dir;
                        }
                    }
                }

                if (!valid)
                {
                    await SendMessageAsync(session, new VideohubNakMessage(), cancellationToken).ConfigureAwait(false);
                    WireLog.Record("TX", session.RemoteEndPoint, "NAK (serial dir invalid)", "NAK\\n\\n", sw.Elapsed.TotalMilliseconds);
                    return;
                }

                await SendMessageAsync(session, new VideohubAckMessage(), cancellationToken).ConfigureAwait(false);
                WireLog.Record("TX", session.RemoteEndPoint, "ACK", "ACK\\n\\n", sw.Elapsed.TotalMilliseconds);
                if (applied.Count > 0)
                {
                    await BroadcastMessageAsync(new VideohubSerialDirectionsMessage(applied), cancellationToken)
                        .ConfigureAwait(false);
                }
                break;
            }

            default:
                await SendMessageAsync(session, new VideohubNakMessage(), cancellationToken).ConfigureAwait(false);
                WireLog.Record("TX", session.RemoteEndPoint, "NAK (unsupported)", "NAK\\n\\n", sw.Elapsed.TotalMilliseconds);
                break;
        }
    }

    private static string DescribeMessage(VideohubMessage message) => message switch
    {
        VideohubPingMessage => "PING",
        VideohubRoutingMessage r => $"ROUTE {r.Section} ({string.Join(", ", r.Routes.Select(kv => $"{kv.Key}<-{kv.Value}"))})",
        VideohubLocksMessage l => $"LOCKS {l.Section} ({string.Join(", ", l.Locks.Select(kv => $"{kv.Key}:{kv.Value}"))})",
        VideohubLabelsMessage lb => $"LABELS {lb.Section} ({lb.Labels.Count} entries)",
        VideohubConfigurationMessage c => $"CONFIG takeMode={c.GlobalTakeMode}",
        VideohubSerialDirectionsMessage s => $"SERIAL DIRS ({s.Directions.Count} entries)",
        _ => message.GetType().Name
    };

    private static Dictionary<int, VideohubLockState> BuildLocksForClientUnlocked(Dictionary<int, Guid?> owners, Guid clientId)
    {
        var result = new Dictionary<int, VideohubLockState>(owners.Count);
        foreach (var (idx, owner) in owners)
        {
            result[idx] = owner is null
                ? VideohubLockState.Unlocked
                : owner == clientId
                    ? VideohubLockState.Owned
                    : VideohubLockState.Locked;
        }

        return result;
    }

    private async Task BroadcastLockUpdateAsync(VideohubLockSection section, IReadOnlyList<int> indices, CancellationToken cancellationToken)
    {
        var sessions = _clients.Values.ToArray();
        foreach (var client in sessions)
        {
            Dictionary<int, VideohubLockState> payloadLocks;
            lock (_stateLock)
            {
                var owners = section switch
                {
                    VideohubLockSection.VideoOutput => _lockOwners,
                    VideohubLockSection.MonitoringOutput => _monitoringLockOwners,
                    VideohubLockSection.SerialPort => _serialLockOwners,
                    _ => throw new ArgumentOutOfRangeException(nameof(section), section, null)
                };

                payloadLocks = new Dictionary<int, VideohubLockState>(indices.Count);
                foreach (var idx in indices)
                {
                    var owner = owners.GetValueOrDefault(idx);
                    payloadLocks[idx] = owner is null
                        ? VideohubLockState.Unlocked
                        : owner == client.Id
                            ? VideohubLockState.Owned
                            : VideohubLockState.Locked;
                }
            }

            var bytes = _codec.Encode(new VideohubLocksMessage(section, payloadLocks));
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
        public string RemoteEndPoint { get; } = client.Client.RemoteEndPoint?.ToString() ?? "unknown";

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
