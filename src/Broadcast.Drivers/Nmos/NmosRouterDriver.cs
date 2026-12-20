using System.Globalization;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Core;
using Broadcast.Protocols.Nmos;

namespace Broadcast.Drivers.Nmos;

public sealed class NmosRouterDriver : IDeviceDriver, IRouterControl
{
    public const string ConnectionLostAlarmCode = "CONNECTION_LOST";
    public const string RouteFailedAlarmCode = "NMOS_ROUTE_FAILED";
    public static readonly TimeSpan DefaultPollInterval = TimeSpan.FromSeconds(5);

    private readonly IHttpRestTransport _transport;
    private readonly IEventBus _eventBus;
    private readonly IPollingScheduler? _pollingScheduler;
    private readonly IWebSocketClientFactory? _webSocketClientFactory;
    private readonly bool _enableWebSocketSubscriptions;
    private readonly NmosJsonCodec _codec;
    private readonly TimeProvider _timeProvider;
    private readonly string _queryApiVersion;
    private readonly string _connectionApiVersion;
    private readonly TimeSpan _pollInterval;
    private readonly string _pollJobId;

    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private readonly object _stateLock = new();
    private readonly List<IWebSocketConnection> _activeWebSockets = [];

    private readonly Dictionary<string, NmosNode> _nodesById = new(StringComparer.Ordinal);
    private readonly Dictionary<string, NmosDevice> _devicesById = new(StringComparer.Ordinal);
    private readonly Dictionary<string, NmosSender> _sendersById = new(StringComparer.Ordinal);
    private readonly Dictionary<string, NmosReceiver> _receiversById = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _senderIndexById = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _receiverIndexById = new(StringComparer.Ordinal);
    private readonly Dictionary<int, string> _senderIdByIndex = new();
    private readonly Dictionary<int, string> _receiverIdByIndex = new();
    private readonly Dictionary<int, Crosspoint> _crosspointsByDestination = new();
    private readonly Dictionary<string, Alarm> _routeFailedAlarmsByReceiver = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Parameter> _lastParameters = new(StringComparer.Ordinal);

    private IReadOnlyList<RouterPort> _ports = Array.Empty<RouterPort>();
    private Alarm? _connectionLostAlarm;
    private Device _device;
    private ConnectionState _connectionState;
    private CancellationTokenSource? _wsLoopCts;
    private int _isWebSocketActive;
    private int _isStopping;
    private int _nextSenderIndex;
    private int _nextReceiverIndex;
    private int _disposed;

    public NmosRouterDriver(
        Device device,
        IHttpRestTransport transport,
        IEventBus eventBus,
        IPollingScheduler? pollingScheduler = null,
        NmosJsonCodec? codec = null,
        TimeProvider? timeProvider = null,
        string queryApiVersion = NmosConstants.DefaultQueryApiVersion,
        string connectionApiVersion = NmosConstants.DefaultConnectionApiVersion,
        TimeSpan? pollInterval = null,
        IWebSocketClientFactory? webSocketClientFactory = null,
        bool enableWebSocketSubscriptions = true)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(eventBus);

        if (pollInterval is { TotalMilliseconds: <= 0 })
        {
            throw new ArgumentOutOfRangeException(nameof(pollInterval), "pollInterval must be greater than zero.");
        }

        _device = device;
        _transport = transport;
        _eventBus = eventBus;
        _pollingScheduler = pollingScheduler;
        _webSocketClientFactory = webSocketClientFactory;
        _enableWebSocketSubscriptions = enableWebSocketSubscriptions;
        _codec = codec ?? new NmosJsonCodec();
        _timeProvider = timeProvider ?? TimeProvider.System;
        _queryApiVersion = string.IsNullOrWhiteSpace(queryApiVersion)
            ? NmosConstants.DefaultQueryApiVersion
            : queryApiVersion.Trim();
        _connectionApiVersion = string.IsNullOrWhiteSpace(connectionApiVersion)
            ? NmosConstants.DefaultConnectionApiVersion
            : connectionApiVersion.Trim();
        _pollInterval = pollInterval ?? DefaultPollInterval;
        _pollJobId = $"nmos:{device.Id}";
        _connectionState = transport.State;
    }

    public Device Device
    {
        get
        {
            lock (_stateLock)
            {
                return _device;
            }
        }
    }

    public ConnectionState ConnectionState
    {
        get
        {
            lock (_stateLock)
            {
                return _connectionState;
            }
        }
    }

    public bool IsWebSocketActive => Volatile.Read(ref _isWebSocketActive) == 1;

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        Volatile.Write(ref _isStopping, 0);

        await TransitionConnectionStateAsync(ConnectionState.Connecting, cancellationToken).ConfigureAwait(false);
        await _transport.ConnectAsync(cancellationToken).ConfigureAwait(false);

        await RefreshInventoryAsync(cancellationToken).ConfigureAwait(false);

        var wsStarted = false;
        if (_enableWebSocketSubscriptions && _webSocketClientFactory is not null)
        {
            wsStarted = await TryStartWebSocketSubscriptionsAsync(cancellationToken).ConfigureAwait(false);
        }

        if (!wsStarted)
        {
            EnsurePollingStarted(cancellationToken);
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        Volatile.Write(ref _isStopping, 1);
        await StopWebSocketSubscriptionsAsync().ConfigureAwait(false);

        if (_pollingScheduler is not null)
        {
            await _pollingScheduler.StopJobAsync(_pollJobId).ConfigureAwait(false);
        }

        await _transport.DisconnectAsync(cancellationToken).ConfigureAwait(false);
        await TransitionConnectionStateAsync(ConnectionState.Disconnected, cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> RefreshInventoryAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);

        await _refreshLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var nodesResponse = await _transport
                .GetAsync(NmosJsonCodec.BuildQueryPath("nodes", _queryApiVersion), cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            nodesResponse.EnsureSuccessStatusCode();

            var devicesResponse = await _transport
                .GetAsync(NmosJsonCodec.BuildQueryPath("devices", _queryApiVersion), cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            devicesResponse.EnsureSuccessStatusCode();

            var sendersResponse = await _transport
                .GetAsync(NmosJsonCodec.BuildQueryPath("senders", _queryApiVersion), cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            sendersResponse.EnsureSuccessStatusCode();

            var receiversResponse = await _transport
                .GetAsync(NmosJsonCodec.BuildQueryPath("receivers", _queryApiVersion), cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            receiversResponse.EnsureSuccessStatusCode();

            var nodes = _codec.DeserializeNodes(nodesResponse.Body);
            var devices = _codec.DeserializeDevices(devicesResponse.Body);
            var senders = _codec.DeserializeSenders(sendersResponse.Body);
            var receivers = _codec.DeserializeReceivers(receiversResponse.Body);

            await ApplyInventorySnapshotAsync(nodes, devices, senders, receivers, cancellationToken)
                .ConfigureAwait(false);

            await TransitionConnectionStateAsync(ConnectionState.Connected, cancellationToken)
                .ConfigureAwait(false);
            await ClearConnectionLostAlarmAsync(cancellationToken).ConfigureAwait(false);

            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException or IOException or FormatException or InvalidOperationException)
        {
            await TransitionConnectionStateAsync(ConnectionState.Faulted, cancellationToken)
                .ConfigureAwait(false);
            await RaiseConnectionLostAlarmAsync(ex.Message, cancellationToken).ConfigureAwait(false);
            return false;
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    public Task<IReadOnlyList<RouterPort>> GetPortsAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_stateLock)
        {
            return Task.FromResult(_ports);
        }
    }

    public Task<IReadOnlyList<Crosspoint>> GetCrosspointsAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_stateLock)
        {
            IReadOnlyList<Crosspoint> snapshot = _crosspointsByDestination.Values
                .OrderBy(c => c.DestinationIndex)
                .ToArray();
            return Task.FromResult(snapshot);
        }
    }

    public Task<Crosspoint> RouteAsync(
        int destinationIndex,
        int sourceIndex,
        string level = "Video",
        CancellationToken cancellationToken = default) =>
        TakeAsync(destinationIndex, sourceIndex, level, cancellationToken);

    public async Task<Crosspoint> TakeAsync(
        int destinationIndex,
        int sourceIndex,
        string level = "Video",
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);

        NmosReceiver receiver;
        NmosSender sender;
        NmosDevice? receiverDevice;
        NmosDevice? senderDevice;

        lock (_stateLock)
        {
            if (!_receiverIdByIndex.TryGetValue(destinationIndex, out var receiverId) ||
                !_receiversById.TryGetValue(receiverId, out var resolvedReceiver))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(destinationIndex),
                    destinationIndex,
                    $"NMOS receiver index {destinationIndex} is not registered on device '{_device.Id}'.");
            }

            if (!_senderIdByIndex.TryGetValue(sourceIndex, out var senderId) ||
                !_sendersById.TryGetValue(senderId, out var resolvedSender))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(sourceIndex),
                    sourceIndex,
                    $"NMOS sender index {sourceIndex} is not registered on device '{_device.Id}'.");
            }

            receiver = resolvedReceiver;
            sender = resolvedSender;
            receiverDevice = receiver.DeviceId is not null
                ? _devicesById.GetValueOrDefault(receiver.DeviceId)
                : null;
            senderDevice = sender.DeviceId is not null
                ? _devicesById.GetValueOrDefault(sender.DeviceId)
                : null;
        }

        try
        {
            if (receiverDevice is null)
            {
                throw new InvalidOperationException(
                    $"NMOS receiver '{receiver.Id}' is missing parent device '{receiver.DeviceId}' in IS-04 inventory.");
            }

            var stagedUri = NmosJsonCodec.ResolveReceiverStagedUri(
                receiverDevice,
                receiver.Id,
                _connectionApiVersion);

            string? sdpContent = null;
            var sdpUri = NmosJsonCodec.ResolveSenderTransportFileUri(
                sender,
                senderDevice,
                _connectionApiVersion);

            if (sdpUri is not null)
            {
                var sdpResponse = await _transport
                    .GetAsync(sdpUri.ToString(), cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                sdpResponse.EnsureSuccessStatusCode();
                sdpContent = sdpResponse.Body;
            }

            var stageRequest = _codec.CreateImmediateActivationRequest(sender.Id, sdpContent);
            var payload = _codec.SerializeReceiverStageRequest(stageRequest);

            var patchResponse = await _transport
                .PatchAsync(stagedUri.ToString(), payload, "application/json", cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            if (patchResponse.StatusCode != 200)
            {
                throw new InvalidOperationException(
                    $"NMOS IS-05 PATCH '{stagedUri}' returned HTTP {patchResponse.StatusCode}: {patchResponse.Body}");
            }

            var now = _timeProvider.GetUtcNow();
            var effectiveLevel = string.IsNullOrWhiteSpace(level)
                ? NmosJsonCodec.MapFormatToLevel(receiver.Format) ?? "Video"
                : level;

            Crosspoint updated;
            Crosspoint? previous;
            string deviceId;

            lock (_stateLock)
            {
                deviceId = _device.Id;
                _crosspointsByDestination.TryGetValue(destinationIndex, out previous);
                updated = new Crosspoint(deviceId, destinationIndex, sourceIndex, effectiveLevel, IsLocked: false, UpdatedAt: now);
                _crosspointsByDestination[destinationIndex] = updated;
            }

            await ClearRouteFailedAlarmAsync(receiver.Id, cancellationToken).ConfigureAwait(false);
            await _eventBus.PublishAsync(
                    new CrosspointChangedEvent(deviceId, updated, now, previous),
                    cancellationToken)
                .ConfigureAwait(false);

            return updated;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException or IOException or FormatException or InvalidOperationException)
        {
            var reason = $"Failed to route NMOS sender '{sender.Id}' to receiver '{receiver.Id}': {ex.Message}";
            await RaiseRouteFailedAlarmAsync(receiver.Id, reason, cancellationToken).ConfigureAwait(false);
            throw ex is InvalidOperationException
                ? ex
                : new InvalidOperationException(reason, ex);
        }
    }

    public async Task DisconnectReceiverAsync(int destinationIndex, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);

        NmosReceiver receiver;
        NmosDevice? receiverDevice;

        lock (_stateLock)
        {
            if (!_receiverIdByIndex.TryGetValue(destinationIndex, out var receiverId) ||
                !_receiversById.TryGetValue(receiverId, out var resolvedReceiver))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(destinationIndex),
                    destinationIndex,
                    $"NMOS receiver index {destinationIndex} is not registered on device '{_device.Id}'.");
            }

            receiver = resolvedReceiver;
            receiverDevice = receiver.DeviceId is not null
                ? _devicesById.GetValueOrDefault(receiver.DeviceId)
                : null;
        }

        try
        {
            if (receiverDevice is null)
            {
                throw new InvalidOperationException(
                    $"NMOS receiver '{receiver.Id}' is missing parent device '{receiver.DeviceId}' in IS-04 inventory.");
            }

            var stagedUri = NmosJsonCodec.ResolveReceiverStagedUri(
                receiverDevice,
                receiver.Id,
                _connectionApiVersion);

            var payload = _codec.SerializeReceiverStageRequest(_codec.CreateDisconnectRequest());
            var patchResponse = await _transport
                .PatchAsync(stagedUri.ToString(), payload, "application/json", cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            if (patchResponse.StatusCode != 200)
            {
                throw new InvalidOperationException(
                    $"NMOS IS-05 disconnect PATCH '{stagedUri}' returned HTTP {patchResponse.StatusCode}: {patchResponse.Body}");
            }

            lock (_stateLock)
            {
                _crosspointsByDestination.Remove(destinationIndex);
            }

            await ClearRouteFailedAlarmAsync(receiver.Id, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException or IOException or FormatException or InvalidOperationException)
        {
            var reason = $"Failed to disconnect NMOS receiver '{receiver.Id}': {ex.Message}";
            await RaiseRouteFailedAlarmAsync(receiver.Id, reason, cancellationToken).ConfigureAwait(false);
            throw ex is InvalidOperationException
                ? ex
                : new InvalidOperationException(reason, ex);
        }
    }

    public async Task<CommandResult> ExecuteCommandAsync(
        Command command,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        ArgumentNullException.ThrowIfNull(command);

        var action = command.Action.Trim().ToLowerInvariant();
        try
        {
            switch (action)
            {
                case "route" or "take":
                {
                    var destination = GetRequiredIntArg(command, "destination");
                    var source = GetRequiredIntArg(command, "source");
                    var level = GetOptionalStringArg(command, "level") ?? "Video";
                    var xpt = await TakeAsync(destination, source, level, cancellationToken).ConfigureAwait(false);
                    return new CommandResult(
                        command.Id,
                        true,
                        $"NMOS routed {xpt.Level} destination {xpt.DestinationIndex} to source {xpt.SourceIndex}.",
                        _timeProvider.GetUtcNow());
                }

                case "disconnect":
                {
                    var destination = GetRequiredIntArg(command, "destination");
                    await DisconnectReceiverAsync(destination, cancellationToken).ConfigureAwait(false);
                    return new CommandResult(
                        command.Id,
                        true,
                        $"NMOS receiver destination {destination} disconnected.",
                        _timeProvider.GetUtcNow());
                }

                case "refresh" or "poll":
                {
                    var ok = await RefreshInventoryAsync(cancellationToken).ConfigureAwait(false);
                    return new CommandResult(
                        command.Id,
                        ok,
                        ok ? "NMOS IS-04 inventory refreshed." : "NMOS IS-04 inventory refresh failed.",
                        _timeProvider.GetUtcNow());
                }

                default:
                    return new CommandResult(
                        command.Id,
                        false,
                        $"Unsupported command action '{command.Action}'.",
                        _timeProvider.GetUtcNow());
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new CommandResult(command.Id, false, ex.Message, _timeProvider.GetUtcNow());
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await StopAsync(CancellationToken.None).ConfigureAwait(false);
        _refreshLock.Dispose();
    }

    private async Task ApplyInventorySnapshotAsync(
        IReadOnlyList<NmosNode> nodes,
        IReadOnlyList<NmosDevice> devices,
        IReadOnlyList<NmosSender> senders,
        IReadOnlyList<NmosReceiver> receivers,
        CancellationToken cancellationToken)
    {
        var now = _timeProvider.GetUtcNow();
        var parameterEvents = new List<ParameterChangedEvent>();
        var crosspointEvents = new List<CrosspointChangedEvent>();
        RouterInventoryChangedEvent? inventoryEvent = null;

        lock (_stateLock)
        {
            var deviceId = _device.Id;

            _nodesById.Clear();
            foreach (var node in nodes)
            {
                _nodesById[node.Id] = node;
            }

            _devicesById.Clear();
            foreach (var device in devices)
            {
                _devicesById[device.Id] = device;
            }

            _sendersById.Clear();
            foreach (var sender in senders)
            {
                _sendersById[sender.Id] = sender;
            }

            _receiversById.Clear();
            foreach (var receiver in receivers)
            {
                _receiversById[receiver.Id] = receiver;
            }

            RebuildInventoryLocked(
                deviceId,
                nodes.Count,
                devices.Count,
                senders,
                receivers,
                now,
                parameterEvents,
                crosspointEvents,
                out inventoryEvent);
        }

        foreach (var evt in parameterEvents)
        {
            await _eventBus.PublishAsync(evt, cancellationToken).ConfigureAwait(false);
        }

        if (inventoryEvent is not null)
        {
            await _eventBus.PublishAsync(inventoryEvent, cancellationToken).ConfigureAwait(false);
        }

        foreach (var evt in crosspointEvents)
        {
            await _eventBus.PublishAsync(evt, cancellationToken).ConfigureAwait(false);
        }
    }

    private void RecordParameter(
        string deviceId,
        string id,
        string name,
        int value,
        DateTimeOffset now,
        List<ParameterChangedEvent> events)
    {
        _lastParameters.TryGetValue(id, out var previous);
        var updated = new Parameter(deviceId, id, name, value, now);
        _lastParameters[id] = updated;

        if (previous is null || !Equals(previous.Value, updated.Value))
        {
            events.Add(new ParameterChangedEvent(deviceId, updated, now, previous));
        }
    }

    private async Task TransitionConnectionStateAsync(ConnectionState newState, CancellationToken cancellationToken)
    {
        ConnectionState previous;
        string deviceId;
        var now = _timeProvider.GetUtcNow();

        lock (_stateLock)
        {
            previous = _connectionState;
            _connectionState = newState;
            _device = _device with { ConnectionState = newState };
            deviceId = _device.Id;
        }

        if (previous == newState)
        {
            return;
        }

        try
        {
            await _eventBus.PublishAsync(
                    new ConnectionStateChangedEvent(deviceId, previous, newState, now),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private async Task RaiseConnectionLostAlarmAsync(string reason, CancellationToken cancellationToken)
    {
        Alarm alarm;
        string deviceId;
        var now = _timeProvider.GetUtcNow();

        lock (_stateLock)
        {
            if (_connectionLostAlarm is not null)
            {
                return;
            }

            deviceId = _device.Id;
            alarm = Alarm.Raise(
                id: $"{deviceId}:connection_lost",
                deviceId: deviceId,
                code: ConnectionLostAlarmCode,
                severity: AlarmSeverity.Critical,
                message: $"NMOS IS-04 Query API unavailable: {reason}",
                raisedAt: now);
            _connectionLostAlarm = alarm;
        }

        try
        {
            await _eventBus.PublishAsync(new AlarmRaisedEvent(deviceId, alarm, now), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private async Task ClearConnectionLostAlarmAsync(CancellationToken cancellationToken)
    {
        Alarm? cleared = null;
        string deviceId;
        var now = _timeProvider.GetUtcNow();

        lock (_stateLock)
        {
            deviceId = _device.Id;
            if (_connectionLostAlarm is not null)
            {
                cleared = _connectionLostAlarm.Clear(now);
                _connectionLostAlarm = null;
            }
        }

        if (cleared is null)
        {
            return;
        }

        try
        {
            await _eventBus.PublishAsync(new AlarmClearedEvent(deviceId, cleared, now), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private async Task RaiseRouteFailedAlarmAsync(string receiverId, string reason, CancellationToken cancellationToken)
    {
        Alarm alarm;
        string deviceId;
        var now = _timeProvider.GetUtcNow();

        lock (_stateLock)
        {
            deviceId = _device.Id;
            alarm = Alarm.Raise(
                id: $"{deviceId}:route_failed:{receiverId}",
                deviceId: deviceId,
                code: RouteFailedAlarmCode,
                severity: AlarmSeverity.Critical,
                message: reason,
                raisedAt: now);
            _routeFailedAlarmsByReceiver[receiverId] = alarm;
        }

        try
        {
            await _eventBus.PublishAsync(new AlarmRaisedEvent(deviceId, alarm, now), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private async Task ClearRouteFailedAlarmAsync(string receiverId, CancellationToken cancellationToken)
    {
        Alarm? cleared = null;
        string deviceId;
        var now = _timeProvider.GetUtcNow();

        lock (_stateLock)
        {
            deviceId = _device.Id;
            if (_routeFailedAlarmsByReceiver.Remove(receiverId, out var active))
            {
                cleared = active.Clear(now);
            }
        }

        if (cleared is null)
        {
            return;
        }

        try
        {
            await _eventBus.PublishAsync(new AlarmClearedEvent(deviceId, cleared, now), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void EnsurePollingStarted(CancellationToken cancellationToken)
    {
        if (_pollingScheduler is null || Volatile.Read(ref _isStopping) == 1 || Volatile.Read(ref _disposed) == 1)
        {
            return;
        }

        if (!_pollingScheduler.ActiveJobs.Contains(_pollJobId))
        {
            _pollingScheduler.StartJob(
                jobId: _pollJobId,
                interval: _pollInterval,
                callback: async ct => await RefreshInventoryAsync(ct).ConfigureAwait(false),
                runImmediately: false,
                cancellationToken: cancellationToken);
        }
    }

    private async Task<bool> TryStartWebSocketSubscriptionsAsync(CancellationToken cancellationToken)
    {
        if (_webSocketClientFactory is null)
        {
            return false;
        }

        string[] resources = ["/devices", "/senders", "/receivers"];
        var subscriptionsPath = NmosJsonCodec.BuildQueryPath("subscriptions", _queryApiVersion);
        var opened = new List<IWebSocketConnection>(resources.Length);

        try
        {
            foreach (var resourcePath in resources)
            {
                var body = _codec.SerializeSubscriptionRequest(new NmosSubscriptionRequest(resourcePath, MaxUpdateRateMs: 100));
                var response = await _transport
                    .PostAsync(subscriptionsPath, body, "application/json", cancellationToken: cancellationToken)
                    .ConfigureAwait(false);

                if (!response.IsSuccessStatusCode)
                {
                    await CloseConnectionsAsync(opened).ConfigureAwait(false);
                    return false;
                }

                var sub = _codec.DeserializeSubscriptionResponse(response.Body);
                if (!Uri.TryCreate(sub.WsHref, UriKind.Absolute, out var wsUri))
                {
                    await CloseConnectionsAsync(opened).ConfigureAwait(false);
                    return false;
                }

                var conn = await _webSocketClientFactory
                    .ConnectAsync(wsUri, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                opened.Add(conn);
            }

            var wsLoopCts = new CancellationTokenSource();
            lock (_stateLock)
            {
                _wsLoopCts = wsLoopCts;
                _activeWebSockets.Clear();
                _activeWebSockets.AddRange(opened);
            }

            Volatile.Write(ref _isWebSocketActive, 1);

            foreach (var conn in opened)
            {
                _ = Task.Run(() => RunWebSocketListenerAsync(conn, wsLoopCts.Token), CancellationToken.None);
            }

            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await CloseConnectionsAsync(opened).ConfigureAwait(false);
            throw;
        }
        catch
        {
            await CloseConnectionsAsync(opened).ConfigureAwait(false);
            return false;
        }
    }

    private async Task RunWebSocketListenerAsync(IWebSocketConnection connection, CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var text = await connection.ReceiveTextAsync(cancellationToken).ConfigureAwait(false);
                if (text is null)
                {
                    await FallbackFromWebSocketToPollingAsync().ConfigureAwait(false);
                    return;
                }

                if (string.IsNullOrWhiteSpace(text))
                {
                    continue;
                }

                try
                {
                    var envelope = _codec.DeserializeGrainEnvelope(text);
                    await ApplyGrainEnvelopeAsync(envelope, cancellationToken).ConfigureAwait(false);
                }
                catch (FormatException)
                {
                    // Ignore malformed grain frames without tearing down healthy stream.
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Expected on stop/fallback.
        }
        catch
        {
            await FallbackFromWebSocketToPollingAsync().ConfigureAwait(false);
        }
    }

    private async Task FallbackFromWebSocketToPollingAsync()
    {
        if (Volatile.Read(ref _isStopping) == 1 || Volatile.Read(ref _disposed) == 1)
        {
            return;
        }

        if (Interlocked.Exchange(ref _isWebSocketActive, 0) == 0)
        {
            return;
        }

        await StopWebSocketSubscriptionsAsync().ConfigureAwait(false);
        EnsurePollingStarted(CancellationToken.None);
    }

    private async Task StopWebSocketSubscriptionsAsync()
    {
        Volatile.Write(ref _isWebSocketActive, 0);

        CancellationTokenSource? wsCts;
        List<IWebSocketConnection> connections;
        lock (_stateLock)
        {
            wsCts = _wsLoopCts;
            _wsLoopCts = null;
            connections = [.. _activeWebSockets];
            _activeWebSockets.Clear();
        }

        if (wsCts is not null)
        {
            await wsCts.CancelAsync().ConfigureAwait(false);
            wsCts.Dispose();
        }

        await CloseConnectionsAsync(connections).ConfigureAwait(false);
    }

    private static async Task CloseConnectionsAsync(IEnumerable<IWebSocketConnection> connections)
    {
        foreach (var conn in connections)
        {
            try
            {
                await conn.DisposeAsync().ConfigureAwait(false);
            }
            catch
            {
                // Ignore errors while tearing down sockets.
            }
        }
    }

    private async Task ApplyGrainEnvelopeAsync(NmosGrainEnvelope envelope, CancellationToken cancellationToken)
    {
        var topic = envelope.Grain?.Topic?.Trim().Trim('/').ToLowerInvariant();
        var changes = envelope.Grain?.Data;
        if (string.IsNullOrEmpty(topic) || changes is null || changes.Count == 0)
        {
            return;
        }

        var now = _timeProvider.GetUtcNow();
        var parameterEvents = new List<ParameterChangedEvent>();
        var crosspointEvents = new List<CrosspointChangedEvent>();
        RouterInventoryChangedEvent? inventoryEvent = null;

        lock (_stateLock)
        {
            foreach (var change in changes)
            {
                var resourceId = change.Path?.Trim().Trim('/');
                if (change.Post is null || change.Post.Value.ValueKind == System.Text.Json.JsonValueKind.Null)
                {
                    if (!string.IsNullOrEmpty(resourceId))
                    {
                        switch (topic)
                        {
                            case "devices":
                                _devicesById.Remove(resourceId);
                                break;
                            case "senders":
                                _sendersById.Remove(resourceId);
                                break;
                            case "receivers":
                                _receiversById.Remove(resourceId);
                                break;
                        }
                    }

                    continue;
                }

                switch (topic)
                {
                    case "devices":
                    {
                        var device = _codec.DeserializeElement<NmosDevice>(change.Post.Value);
                        _devicesById[device.Id] = device;
                        break;
                    }
                    case "senders":
                    {
                        var sender = _codec.DeserializeElement<NmosSender>(change.Post.Value);
                        _sendersById[sender.Id] = sender;
                        break;
                    }
                    case "receivers":
                    {
                        var receiver = _codec.DeserializeElement<NmosReceiver>(change.Post.Value);
                        _receiversById[receiver.Id] = receiver;
                        break;
                    }
                }
            }

            RebuildInventoryLocked(
                _device.Id,
                _nodesById.Count,
                _devicesById.Count,
                _sendersById.Values.ToArray(),
                _receiversById.Values.ToArray(),
                now,
                parameterEvents,
                crosspointEvents,
                out inventoryEvent);
        }

        foreach (var evt in parameterEvents)
        {
            await _eventBus.PublishAsync(evt, cancellationToken).ConfigureAwait(false);
        }

        if (inventoryEvent is not null)
        {
            await _eventBus.PublishAsync(inventoryEvent, cancellationToken).ConfigureAwait(false);
        }

        foreach (var evt in crosspointEvents)
        {
            await _eventBus.PublishAsync(evt, cancellationToken).ConfigureAwait(false);
        }
    }

    private void RebuildInventoryLocked(
        string deviceId,
        int nodeCount,
        int deviceCount,
        IReadOnlyCollection<NmosSender> senders,
        IReadOnlyCollection<NmosReceiver> receivers,
        DateTimeOffset now,
        List<ParameterChangedEvent> parameterEvents,
        List<CrosspointChangedEvent> crosspointEvents,
        out RouterInventoryChangedEvent? inventoryEvent)
    {
        inventoryEvent = null;

        var newSenders = senders
            .Where(s => !_senderIndexById.ContainsKey(s.Id))
            .OrderBy(s => s.Label ?? s.Id, StringComparer.OrdinalIgnoreCase)
            .ThenBy(s => s.Id, StringComparer.Ordinal);

        foreach (var sender in newSenders)
        {
            var index = _nextSenderIndex++;
            _senderIndexById[sender.Id] = index;
            _senderIdByIndex[index] = sender.Id;
        }

        var newReceivers = receivers
            .Where(r => !_receiverIndexById.ContainsKey(r.Id))
            .OrderBy(r => r.Label ?? r.Id, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Id, StringComparer.Ordinal);

        foreach (var receiver in newReceivers)
        {
            var index = _nextReceiverIndex++;
            _receiverIndexById[receiver.Id] = index;
            _receiverIdByIndex[index] = receiver.Id;
        }

        var updatedPorts = new List<RouterPort>(senders.Count + receivers.Count);

        foreach (var sender in senders.OrderBy(s => _senderIndexById[s.Id]))
        {
            var index = _senderIndexById[sender.Id];
            var label = string.IsNullOrWhiteSpace(sender.Label) ? sender.Id : sender.Label;
            var level = NmosJsonCodec.MapFormatToLevel(sender.Format);
            updatedPorts.Add(new RouterPort(index, label, RouterPortDirection.Input, level, IsLocked: false));
        }

        foreach (var receiver in receivers.OrderBy(r => _receiverIndexById[r.Id]))
        {
            var index = _receiverIndexById[receiver.Id];
            var label = string.IsNullOrWhiteSpace(receiver.Label) ? receiver.Id : receiver.Label;
            var level = NmosJsonCodec.MapFormatToLevel(receiver.Format) ?? "Video";
            updatedPorts.Add(new RouterPort(index, label, RouterPortDirection.Output, level, IsLocked: false));
        }

        if (!_ports.SequenceEqual(updatedPorts))
        {
            _ports = updatedPorts.ToArray();
            inventoryEvent = new RouterInventoryChangedEvent(deviceId, _ports, now);
        }

        foreach (var receiver in receivers)
        {
            var destIndex = _receiverIndexById[receiver.Id];
            var senderId = receiver.Subscription?.SenderId;
            var isActive = receiver.Subscription?.Active ?? false;

            if (isActive &&
                !string.IsNullOrWhiteSpace(senderId) &&
                _senderIndexById.TryGetValue(senderId, out var srcIndex))
            {
                var level = NmosJsonCodec.MapFormatToLevel(receiver.Format) ?? "Video";
                _crosspointsByDestination.TryGetValue(destIndex, out var previous);
                var updated = new Crosspoint(deviceId, destIndex, srcIndex, level, IsLocked: false, UpdatedAt: now);

                if (previous is null || previous.SourceIndex != updated.SourceIndex || !string.Equals(previous.Level, updated.Level, StringComparison.Ordinal))
                {
                    _crosspointsByDestination[destIndex] = updated;
                    crosspointEvents.Add(new CrosspointChangedEvent(deviceId, updated, now, previous));
                }
            }
        }

        var staleDestinations = _crosspointsByDestination.Keys
            .Where(dest => !_receiverIdByIndex.TryGetValue(dest, out var rid) || !_receiversById.ContainsKey(rid))
            .ToArray();
        foreach (var stale in staleDestinations)
        {
            _crosspointsByDestination.Remove(stale);
        }

        RecordParameter(deviceId, "nmos.nodes", "NMOS Nodes", nodeCount, now, parameterEvents);
        RecordParameter(deviceId, "nmos.devices", "NMOS Devices", deviceCount, now, parameterEvents);
        RecordParameter(deviceId, "nmos.senders", "NMOS Senders", senders.Count, now, parameterEvents);
        RecordParameter(deviceId, "nmos.receivers", "NMOS Receivers", receivers.Count, now, parameterEvents);
    }

    private static int GetRequiredIntArg(Command command, string name)
    {
        if (command.Arguments is null || !command.Arguments.TryGetValue(name, out var raw) || raw is null)
        {
            throw new ArgumentException($"Command '{command.Action}' requires integer argument '{name}'.");
        }

        return Convert.ToInt32(raw, CultureInfo.InvariantCulture);
    }

    private static string? GetOptionalStringArg(Command command, string name)
    {
        if (command.Arguments is null || !command.Arguments.TryGetValue(name, out var raw) || raw is null)
        {
            return null;
        }

        return Convert.ToString(raw, CultureInfo.InvariantCulture);
    }
}
