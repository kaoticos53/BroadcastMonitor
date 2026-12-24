using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Broadcast.Core;
using Broadcast.Protocols.EmberPlus;
using Broadcast.Protocols.HyperDeck;
using Broadcast.Protocols.Prtp;
using Broadcast.Protocols.Swp08;
using Broadcast.Protocols.TslUmd;
using Broadcast.Protocols.Videohub;
using Broadcast.Simulators.Profiles;

namespace Broadcast.Simulators;

public enum AddInstanceOutcome
{
    Created,
    Updated,
    Conflict,
    Invalid
}

public sealed record SimulatorInstanceSpec(
    string Id,
    SimulatorProtocol Protocol,
    string? BindAddress = null,
    int Port = 0,
    JsonElement? Options = null,
    FaultInjectionOptions? Faults = null);

public sealed record AddInstanceResult(
    AddInstanceOutcome Outcome,
    SimulatorHostManager.IManagedSimulator? Instance = null,
    string? Error = null);

public sealed record SimulatorActionResult(
    bool Found,
    bool Ok,
    string? Message = null,
    object? Data = null);

public sealed class SimulatorHostManager : IAsyncDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly ConcurrentDictionary<string, ManagedInstance> _instances = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _registryLock = new(1, 1);

    private SimulatorHostManager()
    {
    }

    public IReadOnlyList<IManagedSimulator> Instances =>
        _instances.Values.OrderBy(i => i.Id, StringComparer.OrdinalIgnoreCase).ToArray();

    public static SimulatorHostManager CreateEmpty() => new();

    public static SimulatorHostManager FromScenario(SimulatorScenario scenario, IPAddress? bindAddress = null)
    {
        ArgumentNullException.ThrowIfNull(scenario);

        var manager = new SimulatorHostManager();
        foreach (var device in scenario.Devices)
        {
            var inst = CreateManagedInstance(device, bindAddress);
            manager._instances[inst.Id] = inst;
        }

        return manager;
    }

    public IManagedSimulator? GetInstance(string deviceId) =>
        string.IsNullOrWhiteSpace(deviceId) ? null : _instances.GetValueOrDefault(deviceId.Trim());

    public async Task<AddInstanceResult> AddOrReplaceInstanceAsync(
        SimulatorInstanceSpec spec,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(spec);
        if (string.IsNullOrWhiteSpace(spec.Id))
        {
            return new AddInstanceResult(AddInstanceOutcome.Invalid, Error: "Instance id is required.");
        }

        if (spec.Port is < 0 or > 65535)
        {
            return new AddInstanceResult(AddInstanceOutcome.Invalid, Error: "Port must be between 0 and 65535.");
        }

        var id = spec.Id.Trim();
        var bindAddress = IPAddress.Loopback;
        if (!string.IsNullOrWhiteSpace(spec.BindAddress))
        {
            if (!IPAddress.TryParse(spec.BindAddress.Trim(), out var parsedIp))
            {
                return new AddInstanceResult(AddInstanceOutcome.Invalid, Error: $"Invalid bindAddress '{spec.BindAddress}'.");
            }

            bindAddress = parsedIp;
        }

        SimulatorProfile profile;
        try
        {
            profile = BuildProfileFromSpec(id, spec);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or NotSupportedException)
        {
            return new AddInstanceResult(AddInstanceOutcome.Invalid, Error: ex.Message);
        }

        await _registryLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Check endpoint conflict against other active instances when explicit port > 0.
            if (spec.Port > 0)
            {
                var bindText = bindAddress.ToString();
                var colliding = _instances.Values.FirstOrDefault(existing =>
                    !string.Equals(existing.Id, id, StringComparison.OrdinalIgnoreCase) &&
                    existing.IsListening &&
                    existing.Port == spec.Port &&
                    string.Equals(existing.BindAddress, bindText, StringComparison.OrdinalIgnoreCase));

                if (colliding is not null)
                {
                    return new AddInstanceResult(
                        AddInstanceOutcome.Conflict,
                        Error: $"Endpoint {bindText}:{spec.Port} is already in use by instance '{colliding.Id}'.");
                }
            }

            var existed = _instances.TryGetValue(id, out var previous);
            if (previous is not null)
            {
                _instances.TryRemove(id, out _);
                await previous.DisposeAsync().ConfigureAwait(false);
            }

            var resolved = new ResolvedScenarioDevice(id, profile, spec.Port);
            var created = CreateManagedInstance(resolved, bindAddress);

            try
            {
                await created.StartAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (SocketException ex) when (ex.SocketErrorCode is SocketError.AddressAlreadyInUse or SocketError.AccessDenied)
            {
                await created.DisposeAsync().ConfigureAwait(false);
                return new AddInstanceResult(AddInstanceOutcome.Conflict, Error: ex.Message);
            }
            catch (Exception ex)
            {
                await created.DisposeAsync().ConfigureAwait(false);
                return new AddInstanceResult(AddInstanceOutcome.Invalid, Error: ex.Message);
            }

            _instances[id] = created;
            return new AddInstanceResult(existed ? AddInstanceOutcome.Updated : AddInstanceOutcome.Created, created);
        }
        finally
        {
            _registryLock.Release();
        }
    }

    public async Task<bool> RemoveInstanceAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return false;

        await _registryLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!_instances.TryRemove(deviceId.Trim(), out var removed))
            {
                return false;
            }

            await removed.DisposeAsync().ConfigureAwait(false);
            return true;
        }
        finally
        {
            _registryLock.Release();
        }
    }

    public async Task StartAllAsync(CancellationToken cancellationToken = default)
    {
        foreach (var instance in Instances)
        {
            await ((ManagedInstance)instance).StartAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task DropAllAsync(CancellationToken cancellationToken = default)
    {
        foreach (var instance in Instances)
        {
            await ((ManagedInstance)instance).DropAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public int ToggleHighLatencyAll(int extraDelayMs = 400)
    {
        var active = 0;
        foreach (var instance in Instances)
        {
            active = ((ManagedInstance)instance).ToggleHighLatency(extraDelayMs);
        }

        return active;
    }

    public async Task<bool> DropDeviceAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        var inst = FindInstance(deviceId);
        if (inst is null) return false;
        await inst.DropAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    public async Task<bool> ResumeDeviceAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        var inst = FindInstance(deviceId);
        if (inst is null) return false;
        await inst.StartAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    public bool TrySetLatency(string deviceId, int latencyMs, out int appliedLatencyMs)
    {
        var inst = FindInstance(deviceId);
        if (inst is null)
        {
            appliedLatencyMs = 0;
            return false;
        }

        appliedLatencyMs = inst.SetExtraLatency(latencyMs);
        return true;
    }

    public bool TrySetForceNak(string deviceId, bool enabled)
    {
        var inst = FindInstance(deviceId);
        if (inst is null) return false;
        inst.Faults.SetForceNak(enabled);
        inst.WireLog.Record("FAULT", "control", enabled ? "Force NAK enabled" : "Force NAK disabled");
        return true;
    }

    public bool TrySetTimeoutNoAck(string deviceId, bool enabled)
    {
        var inst = FindInstance(deviceId);
        if (inst is null) return false;
        inst.Faults.SetTimeoutNoAck(enabled);
        inst.WireLog.Record("FAULT", "control", enabled ? "Timeout (no ACK) enabled" : "Timeout (no ACK) disabled");
        return true;
    }

    public bool TrySetPacketLoss(string deviceId, int percent, out int appliedPercent)
    {
        var inst = FindInstance(deviceId);
        if (inst is null)
        {
            appliedPercent = 0;
            return false;
        }

        appliedPercent = inst.Faults.SetPacketLossPercent(percent);
        inst.WireLog.Record("FAULT", "control", $"Packet loss set to {appliedPercent}%");
        return true;
    }

    public async Task<bool> ClearFaultsAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        var inst = FindInstance(deviceId);
        if (inst is null) return false;
        inst.Faults.ClearRuntimeFaults();
        inst.WireLog.Record("SYS", "control", "Cleared all runtime faults");
        await inst.StartAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    public async Task<SimulatorActionResult> ExecuteActionAsync(
        string deviceId,
        JsonElement body,
        CancellationToken cancellationToken = default)
    {
        var inst = FindInstance(deviceId);
        if (inst is null)
        {
            return new SimulatorActionResult(Found: false, Ok: false, Message: $"Device '{deviceId}' not found.");
        }

        var actionName = TryGetString(body, "action");
        if (string.IsNullOrWhiteSpace(actionName))
        {
            return new SimulatorActionResult(Found: true, Ok: false, Message: "action is required.");
        }

        try
        {
            var (ok, message, data) = await inst.ExecuteActionAsync(actionName.Trim(), body, cancellationToken).ConfigureAwait(false);
            return new SimulatorActionResult(Found: true, Ok: ok, Message: message, Data: data);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return new SimulatorActionResult(Found: true, Ok: false, Message: ex.Message);
        }
    }

    public async Task<(bool Found, string? Status)> ToggleSignalLossAsync(
        string deviceId,
        int inputIndex = 0,
        CancellationToken cancellationToken = default)
    {
        var inst = FindInstance(deviceId);
        if (inst is null) return (false, null);
        if (inst.ToggleSignalLossAsync is null) return (true, "not_supported");
        var status = await inst.ToggleSignalLossAsync(inputIndex, cancellationToken).ConfigureAwait(false);
        return (true, status);
    }

    public async Task<IReadOnlyList<(string Id, string Status)>> ToggleVideohubSignalLossAsync(
        int inputIndex = 0,
        CancellationToken cancellationToken = default)
    {
        var results = new List<(string Id, string Status)>();
        foreach (var instance in _instances.Values)
        {
            if (instance.ToggleSignalLossAsync is not null)
            {
                var next = await instance.ToggleSignalLossAsync(inputIndex, cancellationToken).ConfigureAwait(false);
                results.Add((instance.Id, next));
            }
        }

        return results;
    }

    public async ValueTask DisposeAsync()
    {
        await _registryLock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            foreach (var (_, instance) in _instances.ToArray())
            {
                await instance.DisposeAsync().ConfigureAwait(false);
            }

            _instances.Clear();
        }
        finally
        {
            _registryLock.Release();
            _registryLock.Dispose();
        }
    }

    private ManagedInstance? FindInstance(string deviceId) =>
        string.IsNullOrWhiteSpace(deviceId) ? null : _instances.GetValueOrDefault(deviceId.Trim());

    private static SimulatorProfile BuildProfileFromSpec(string id, SimulatorInstanceSpec spec)
    {
        VideohubProfileOptions? vh = null;
        Swp08ProfileOptions? swp = null;
        TslUmdProfileOptions? tsl = null;
        NmosProfileOptions? nmos = null;
        HyperDeckProfileOptions? hd = null;
        SnmpProfileOptions? snmp = null;
        EmberPlusProfileOptions? ember = null;
        PrtpProfileOptions? prtp = null;

        if (spec.Options is { ValueKind: JsonValueKind.Object } opts)
        {
            switch (spec.Protocol)
            {
                case SimulatorProtocol.Videohub:
                    vh = opts.Deserialize<VideohubProfileOptions>(JsonOptions);
                    break;
                case SimulatorProtocol.Swp08:
                    swp = opts.Deserialize<Swp08ProfileOptions>(JsonOptions);
                    break;
                case SimulatorProtocol.TslUmd:
                    tsl = opts.Deserialize<TslUmdProfileOptions>(JsonOptions);
                    break;
                case SimulatorProtocol.Nmos:
                    nmos = opts.Deserialize<NmosProfileOptions>(JsonOptions);
                    break;
                case SimulatorProtocol.HyperDeck:
                    hd = opts.Deserialize<HyperDeckProfileOptions>(JsonOptions);
                    break;
                case SimulatorProtocol.Snmp:
                    snmp = opts.Deserialize<SnmpProfileOptions>(JsonOptions);
                    break;
                case SimulatorProtocol.EmberPlus:
                    ember = opts.Deserialize<EmberPlusProfileOptions>(JsonOptions);
                    break;
                case SimulatorProtocol.Prtp:
                    prtp = opts.Deserialize<PrtpProfileOptions>(JsonOptions);
                    break;
                default:
                    throw new NotSupportedException($"Unsupported protocol '{spec.Protocol}'.");
            }
        }

        return new SimulatorProfile(
            Id: id,
            Name: id,
            Protocol: spec.Protocol,
            Port: spec.Port,
            Videohub: vh,
            Swp08: swp,
            TslUmd: tsl,
            Nmos: nmos,
            Faults: spec.Faults,
            HyperDeck: hd,
            Snmp: snmp,
            EmberPlus: ember,
            Prtp: prtp);
    }

    private static ManagedInstance CreateManagedInstance(ResolvedScenarioDevice device, IPAddress? bindAddress)
    {
        var profile = device.Profile;
        switch (profile.Protocol)
        {
            case SimulatorProtocol.Videohub:
            {
                var opts = profile.Videohub ?? new VideohubProfileOptions();
                var port = device.Port >= 0 ? device.Port : VideohubConstants.DefaultPort;
                var sim = new VideohubTcpSimulator(opts, port, bindAddress, profile.Faults);
                return new ManagedInstance(
                    id: device.Id,
                    protocol: SimulatorProtocol.Videohub,
                    getBindAddress: () => sim.BindAddress.ToString(),
                    getPort: () => sim.Port,
                    getIsListening: () => sim.IsListening,
                    getClients: () => sim.ConnectedClientCount,
                    getStatusSummary: () =>
                        $"Routes={sim.GetRoutingSnapshot().Count}, Clients={sim.ConnectedClientCount}, ExtraDelay={sim.Faults.ExtraLatencyMs}ms",
                    getExtraLatencyMs: () => sim.Faults.ExtraLatencyMs,
                    wireLog: sim.WireLog,
                    faults: sim.Faults,
                    getStateSnapshot: sim.GetStateSnapshot,
                    startAsync: ct => sim.StartListeningAsync(ct),
                    dropAsync: _ => sim.StopListeningAndDropClientsAsync(),
                    toggleHighLatency: ms => sim.Faults.ToggleHighLatency(ms),
                    setExtraLatency: ms => sim.Faults.SetExtraLatency(ms),
                    toggleSignalLossAsync: (idx, ct) => sim.ToggleInputSignalLossAsync(idx, ct),
                    executeActionAsync: async (action, body, ct) =>
                    {
                        switch (action.ToLowerInvariant())
                        {
                            case "front_panel_take":
                            {
                                var dest = TryGetInt(body, "destination") ?? 0;
                                var src = TryGetInt(body, "source") ?? 0;
                                await sim.FrontPanelRouteAsync(dest, src, ct).ConfigureAwait(false);
                                return (true, $"Routed OUT {dest + 1} <- IN {src + 1}", null);
                            }
                            case "external_lock":
                            {
                                var dest = TryGetInt(body, "destination") ?? 0;
                                var locked = TryGetBool(body, "locked") ?? true;
                                await sim.SetExternalLockAsync(dest, locked, ct).ConfigureAwait(false);
                                return (true, $"OUT {dest + 1} locked={locked}", null);
                            }
                            case "toggle_sdi_loss":
                            {
                                var inputIndex = TryGetInt(body, "inputIndex") ?? 0;
                                var status = await sim.ToggleInputSignalLossAsync(inputIndex, ct).ConfigureAwait(false);
                                return (true, $"IN {inputIndex + 1} -> {status}", new { status });
                            }
                            default:
                                return (false, $"Unsupported Videohub action '{action}'.", null);
                        }
                    },
                    disposeAsync: () => sim.DisposeAsync());
            }

            case SimulatorProtocol.Swp08:
            {
                var opts = profile.Swp08 ?? new Swp08ProfileOptions();
                var port = device.Port >= 0 ? device.Port : Swp08Constants.DefaultPort;
                var sim = new Swp08TcpSimulator(opts, port, bindAddress, profile.Faults);
                return new ManagedInstance(
                    id: device.Id,
                    protocol: SimulatorProtocol.Swp08,
                    getBindAddress: () => sim.BindAddress.ToString(),
                    getPort: () => sim.Port,
                    getIsListening: () => sim.IsListening,
                    getClients: () => sim.ConnectedClientCount,
                    getStatusSummary: () =>
                        $"Routes={sim.GetRoutingSnapshot().Count}, Clients={sim.ConnectedClientCount}, ExtraDelay={sim.Faults.ExtraLatencyMs}ms",
                    getExtraLatencyMs: () => sim.Faults.ExtraLatencyMs,
                    wireLog: sim.WireLog,
                    faults: sim.Faults,
                    getStateSnapshot: sim.GetStateSnapshot,
                    startAsync: ct => sim.StartListeningAsync(ct),
                    dropAsync: ct => sim.StopListeningAndDropClientsAsync(ct),
                    toggleHighLatency: ms => sim.Faults.ToggleHighLatency(ms),
                    setExtraLatency: ms => sim.Faults.SetExtraLatency(ms),
                    toggleSignalLossAsync: null,
                    executeActionAsync: async (action, body, ct) =>
                    {
                        if (string.Equals(action, "front_panel_take", StringComparison.OrdinalIgnoreCase))
                        {
                            var matrix = (byte)(TryGetInt(body, "matrix") ?? 0);
                            var level = (byte)(TryGetInt(body, "level") ?? 0);
                            var dest = TryGetInt(body, "destination") ?? 0;
                            var src = TryGetInt(body, "source") ?? 0;
                            await sim.FrontPanelRouteAsync(matrix, level, dest, src, ct).ConfigureAwait(false);
                            return (true, $"Routed M{matrix}/L{level} OUT {dest + 1} <- IN {src + 1}", null);
                        }
                        return (false, $"Unsupported SW-P-08 action '{action}'.", null);
                    },
                    disposeAsync: () => sim.DisposeAsync());
            }

            case SimulatorProtocol.TslUmd:
            {
                var opts = profile.TslUmd ?? new TslUmdProfileOptions();
                var port = device.Port >= 0 ? device.Port : TslUmdConstants.DefaultPort;
                var sim = new TslUmdSimulator(opts, port, bindAddress, profile.Faults);
                return new ManagedInstance(
                    id: device.Id,
                    protocol: SimulatorProtocol.TslUmd,
                    getBindAddress: () => sim.BindAddress.ToString(),
                    getPort: () => sim.Port,
                    getIsListening: () => sim.IsListening,
                    getClients: () => sim.ConnectedClientCount,
                    getStatusSummary: () =>
                        $"Displays={sim.GetDisplaysSnapshot().Count}, Clients={sim.ConnectedClientCount}, ExtraDelay={sim.Faults.ExtraLatencyMs}ms",
                    getExtraLatencyMs: () => sim.Faults.ExtraLatencyMs,
                    wireLog: sim.WireLog,
                    faults: sim.Faults,
                    getStateSnapshot: sim.GetStateSnapshot,
                    startAsync: ct => sim.StartListeningAsync(ct),
                    dropAsync: ct => sim.StopListeningAndDropClientsAsync(ct),
                    toggleHighLatency: ms => sim.Faults.ToggleHighLatency(ms),
                    setExtraLatency: ms => sim.Faults.SetExtraLatency(ms),
                    toggleSignalLossAsync: null,
                    executeActionAsync: async (action, body, ct) =>
                    {
                        if (string.Equals(action, "send_test_umd", StringComparison.OrdinalIgnoreCase))
                        {
                            var screen = TryGetInt(body, "screen") ?? 0;
                            var index = TryGetInt(body, "index") ?? 0;
                            var text = TryGetString(body, "text") ?? $"TEST CAM {index + 1}";
                            var left = TryParseTally(TryGetString(body, "leftTally"), TallyState.Red);
                            var right = TryParseTally(TryGetString(body, "rightTally"), TallyState.Green);
                            var txt = TryParseTally(TryGetString(body, "textTally"), TallyState.Off);
                            await sim.SendUpdateAsync(new UmdUpdate(index, text, left, right, txt, screen), cancellationToken: ct).ConfigureAwait(false);
                            return (true, $"Sent UMD S{screen}:#{index} '{text}'", null);
                        }
                        return (false, $"Unsupported TSL UMD action '{action}'.", null);
                    },
                    disposeAsync: () => sim.DisposeAsync());
            }

            case SimulatorProtocol.Nmos:
            {
                var opts = profile.Nmos ?? new NmosProfileOptions();
                var port = device.Port >= 0 ? device.Port : NmosHttpSimulator.DefaultPort;
                var sim = new NmosHttpSimulator(opts, port, bindAddress, profile.Faults);
                return new ManagedInstance(
                    id: device.Id,
                    protocol: SimulatorProtocol.Nmos,
                    getBindAddress: () => sim.BindAddress.ToString(),
                    getPort: () => sim.Port,
                    getIsListening: () => sim.IsListening,
                    getClients: () => sim.ConnectedClientCount,
                    getStatusSummary: () =>
                        $"Routes={sim.GetRoutingSnapshot().Count}, Clients={sim.ConnectedClientCount}, ExtraDelay={sim.Faults.ExtraLatencyMs}ms",
                    getExtraLatencyMs: () => sim.Faults.ExtraLatencyMs,
                    wireLog: sim.WireLog,
                    faults: sim.Faults,
                    getStateSnapshot: sim.GetStateSnapshot,
                    startAsync: ct => sim.StartListeningAsync(ct),
                    dropAsync: ct => sim.StopListeningAndDropClientsAsync(ct),
                    toggleHighLatency: ms => sim.Faults.ToggleHighLatency(ms),
                    setExtraLatency: ms => sim.Faults.SetExtraLatency(ms),
                    toggleSignalLossAsync: null,
                    executeActionAsync: (action, body, _) =>
                    {
                        switch (action.ToLowerInvariant())
                        {
                            case "add_sender":
                            {
                                var label = TryGetString(body, "label") ?? "DYN CAM";
                                var format = TryGetString(body, "format");
                                var sender = sim.AddDynamicSender(label, format);
                                return Task.FromResult<(bool, string?, object?)>((true, $"Added sender '{sender.Label}'", sender));
                            }
                            case "remove_sender":
                            {
                                var senderId = TryGetString(body, "senderId") ?? string.Empty;
                                var ok = sim.RemoveDynamicSender(senderId);
                                return Task.FromResult<(bool, string?, object?)>((ok, ok ? $"Removed sender '{senderId}'" : $"Sender '{senderId}' not found.", null));
                            }
                            default:
                                return Task.FromResult<(bool, string?, object?)>((false, $"Unsupported NMOS action '{action}'.", null));
                        }
                    },
                    disposeAsync: () => sim.DisposeAsync());
            }

            case SimulatorProtocol.HyperDeck:
            {
                var opts = profile.HyperDeck ?? new HyperDeckProfileOptions();
                var port = device.Port >= 0 ? device.Port : HyperDeckConstants.DefaultPort;
                var sim = new HyperDeckTcpSimulator(opts, port, bindAddress, profile.Faults);
                return new ManagedInstance(
                    id: device.Id,
                    protocol: SimulatorProtocol.HyperDeck,
                    getBindAddress: () => sim.BindAddress.ToString(),
                    getPort: () => sim.Port,
                    getIsListening: () => sim.IsListening,
                    getClients: () => sim.ConnectedClientCount,
                    getStatusSummary: () => sim.GetStatusSummary(),
                    getExtraLatencyMs: () => sim.Faults.ExtraLatencyMs,
                    wireLog: sim.WireLog,
                    faults: sim.Faults,
                    getStateSnapshot: sim.GetStateSnapshot,
                    startAsync: ct => sim.StartListeningAsync(ct),
                    dropAsync: _ => sim.StopListeningAndDropClientsAsync(),
                    toggleHighLatency: ms => sim.Faults.ToggleHighLatency(ms),
                    setExtraLatency: ms => sim.Faults.SetExtraLatency(ms),
                    toggleSignalLossAsync: null,
                    executeActionAsync: async (action, body, ct) =>
                    {
                        var msg = await sim.ExecuteLocalActionAsync(action, body, ct).ConfigureAwait(false);
                        return (true, msg, null);
                    },
                    disposeAsync: () => sim.DisposeAsync());
            }

            case SimulatorProtocol.Snmp:
            {
                var opts = profile.Snmp ?? new SnmpProfileOptions();
                var port = device.Port >= 0 ? device.Port : SnmpAgentSimulator.DefaultSimulatedPort;
                var sim = new SnmpAgentSimulator(opts, port, bindAddress, profile.Faults);
                return new ManagedInstance(
                    id: device.Id,
                    protocol: SimulatorProtocol.Snmp,
                    getBindAddress: () => sim.BindAddress.ToString(),
                    getPort: () => sim.Port,
                    getIsListening: () => sim.IsListening,
                    getClients: () => sim.ConnectedClientCount,
                    getStatusSummary: () => $"Profile={Path.GetFileName(opts.ProfilePath)}, ExtraDelay={sim.Faults.ExtraLatencyMs}ms",
                    getExtraLatencyMs: () => sim.Faults.ExtraLatencyMs,
                    wireLog: sim.WireLog,
                    faults: sim.Faults,
                    getStateSnapshot: sim.GetStateSnapshot,
                    startAsync: ct => sim.StartListeningAsync(ct),
                    dropAsync: ct => sim.StopListeningAndDropClientsAsync(ct),
                    toggleHighLatency: ms => sim.Faults.ToggleHighLatency(ms),
                    setExtraLatency: ms => sim.Faults.SetExtraLatency(ms),
                    toggleSignalLossAsync: null,
                    executeActionAsync: async (action, body, ct) =>
                    {
                        switch (action.ToLowerInvariant())
                        {
                            case "set_metric":
                            {
                                var target = TryGetString(body, "metricId") ?? TryGetString(body, "oid") ?? string.Empty;
                                var value = TryGetScalar(body, "value");
                                var index = TryGetInt(body, "index");
                                if (string.IsNullOrWhiteSpace(target) || value is null)
                                {
                                    return (false, "metricId/oid and value are required.", null);
                                }
                                sim.SetMetricValue(target, value, index);
                                return (true, $"Set SNMP metric '{target}' = {value}", null);
                            }
                            case "send_trap":
                            {
                                var trapId = TryGetString(body, "trapId") ?? TryGetString(body, "alarmCode") ?? string.Empty;
                                var targetHost = TryGetString(body, "targetHost");
                                var targetPort = TryGetInt(body, "targetPort");
                                Dictionary<string, string>? varbinds = null;
                                if (body.ValueKind == JsonValueKind.Object &&
                                    body.TryGetProperty("varbinds", out var vbEl) &&
                                    vbEl.ValueKind == JsonValueKind.Object)
                                {
                                    varbinds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                                    foreach (var prop in vbEl.EnumerateObject())
                                    {
                                        varbinds[prop.Name] = prop.Value.ValueKind == JsonValueKind.String
                                            ? prop.Value.GetString() ?? string.Empty
                                            : prop.Value.GetRawText();
                                    }
                                }
                                await sim.SendTrapAsync(trapId, varbinds, targetHost, targetPort, ct).ConfigureAwait(false);
                                return (true, $"Sent SNMP trap '{trapId}'", null);
                            }
                            default:
                                return (false, $"Unsupported SNMP action '{action}'.", null);
                        }
                    },
                    disposeAsync: () => sim.DisposeAsync());
            }

            case SimulatorProtocol.EmberPlus:
            {
                var opts = profile.EmberPlus ?? new EmberPlusProfileOptions();
                var port = device.Port >= 0 ? device.Port : S101Constants.DefaultPort;
                var sim = new EmberPlusTcpSimulator(opts, port, bindAddress, profile.Faults);
                return new ManagedInstance(
                    id: device.Id,
                    protocol: SimulatorProtocol.EmberPlus,
                    getBindAddress: () => sim.BindAddress.ToString(),
                    getPort: () => sim.Port,
                    getIsListening: () => sim.IsListening,
                    getClients: () => sim.ConnectedClientCount,
                    getStatusSummary: () => $"Clients={sim.ConnectedClientCount}, ExtraDelay={sim.Faults.ExtraLatencyMs}ms",
                    getExtraLatencyMs: () => sim.Faults.ExtraLatencyMs,
                    wireLog: sim.WireLog,
                    faults: sim.Faults,
                    getStateSnapshot: sim.GetStateSnapshot,
                    startAsync: ct => sim.StartListeningAsync(ct),
                    dropAsync: ct => sim.StopListeningAndDropClientsAsync(ct),
                    toggleHighLatency: ms => sim.Faults.ToggleHighLatency(ms),
                    setExtraLatency: ms => sim.Faults.SetExtraLatency(ms),
                    toggleSignalLossAsync: null,
                    executeActionAsync: async (action, body, ct) =>
                    {
                        if (string.Equals(action, "set_parameter", StringComparison.OrdinalIgnoreCase))
                        {
                            var path = TryGetString(body, "path") ?? TryGetString(body, "identifier") ?? string.Empty;
                            var value = TryGetScalar(body, "value");
                            if (string.IsNullOrWhiteSpace(path))
                            {
                                return (false, "path or identifier is required.", null);
                            }
                            await sim.SetParameterAsync(path, value, ct).ConfigureAwait(false);
                            return (true, $"Set Ember+ '{path}' = {value}", null);
                        }
                        return (false, $"Unsupported Ember+ action '{action}'.", null);
                    },
                    disposeAsync: () => sim.DisposeAsync());
            }

            case SimulatorProtocol.Prtp:
            {
                var opts = profile.Prtp ?? new PrtpProfileOptions();
                var port = device.Port >= 0 ? device.Port : PrtpCodec.DefaultPort;
                var sim = new PrtpUdpSimulator(opts, port, bindAddress, profile.Faults);
                return new ManagedInstance(
                    id: device.Id,
                    protocol: SimulatorProtocol.Prtp,
                    getBindAddress: () => sim.BindAddress.ToString(),
                    getPort: () => sim.Port,
                    getIsListening: () => sim.IsListening,
                    getClients: () => sim.ConnectedClientCount,
                    getStatusSummary: () => $"Clients={sim.ConnectedClientCount}, Keys={opts.KeyCount}, ExtraDelay={sim.Faults.ExtraLatencyMs}ms",
                    getExtraLatencyMs: () => sim.Faults.ExtraLatencyMs,
                    wireLog: sim.WireLog,
                    faults: sim.Faults,
                    getStateSnapshot: sim.GetStateSnapshot,
                    startAsync: ct => sim.StartListeningAsync(ct),
                    dropAsync: ct => sim.StopListeningAndDropClientsAsync(ct),
                    toggleHighLatency: ms => sim.Faults.ToggleHighLatency(ms),
                    setExtraLatency: ms => sim.Faults.SetExtraLatency(ms),
                    toggleSignalLossAsync: null,
                    executeActionAsync: async (action, body, ct) =>
                    {
                        if (string.Equals(action, "trigger_call", StringComparison.OrdinalIgnoreCase))
                        {
                            var keyIndex = TryGetInt(body, "keyIndex") ?? 0;
                            var label = TryGetString(body, "label");
                            await sim.TriggerCallAsync(keyIndex, IntercomLedState.RedBlink, label, ct).ConfigureAwait(false);
                            return (true, $"Triggered PRTP call on key {keyIndex}", null);
                        }
                        return (false, $"Unsupported PRTP action '{action}'.", null);
                    },
                    disposeAsync: () => sim.DisposeAsync());
            }

            default:
                throw new NotSupportedException($"Unsupported protocol '{profile.Protocol}'.");
        }
    }

    private static TallyState TryParseTally(string? raw, TallyState fallback) =>
        Enum.TryParse<TallyState>(raw, ignoreCase: true, out var parsed) ? parsed : fallback;

    private static object? TryGetScalar(JsonElement el, string name)
    {
        if (el.ValueKind != JsonValueKind.Object) return null;
        foreach (var prop in el.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return prop.Value.ValueKind switch
                {
                    JsonValueKind.String => prop.Value.GetString(),
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    JsonValueKind.Number => prop.Value.TryGetInt64(out var l) ? (object)l : prop.Value.GetDouble(),
                    JsonValueKind.Null or JsonValueKind.Undefined => null,
                    _ => prop.Value.GetRawText()
                };
            }
        }
        return null;
    }

    private static int? TryGetInt(JsonElement el, string name)
    {
        if (el.ValueKind != JsonValueKind.Object) return null;
        foreach (var prop in el.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase) &&
                prop.Value.ValueKind == JsonValueKind.Number &&
                prop.Value.TryGetInt32(out var val))
            {
                return val;
            }
        }
        return null;
    }

    private static bool? TryGetBool(JsonElement el, string name)
    {
        if (el.ValueKind != JsonValueKind.Object) return null;
        foreach (var prop in el.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase) &&
                prop.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                return prop.Value.GetBoolean();
            }
        }
        return null;
    }

    private static string? TryGetString(JsonElement el, string name)
    {
        if (el.ValueKind != JsonValueKind.Object) return null;
        foreach (var prop in el.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase) && prop.Value.ValueKind == JsonValueKind.String)
            {
                return prop.Value.GetString();
            }
        }
        return null;
    }

    public interface IManagedSimulator
    {
        string Id { get; }
        SimulatorProtocol Protocol { get; }
        string BindAddress { get; }
        int Port { get; }
        bool IsListening { get; }
        int ConnectedClientCount { get; }
        int ExtraLatencyMs { get; }
        ProtocolWireLog WireLog { get; }
        FaultInjector Faults { get; }
        string GetStatusSummary();
        object GetStateSnapshot();
    }

    private sealed class ManagedInstance(
        string id,
        SimulatorProtocol protocol,
        Func<string> getBindAddress,
        Func<int> getPort,
        Func<bool> getIsListening,
        Func<int> getClients,
        Func<string> getStatusSummary,
        Func<int> getExtraLatencyMs,
        ProtocolWireLog wireLog,
        FaultInjector faults,
        Func<object> getStateSnapshot,
        Func<CancellationToken, Task> startAsync,
        Func<CancellationToken, Task> dropAsync,
        Func<int, int> toggleHighLatency,
        Func<int, int> setExtraLatency,
        Func<int, CancellationToken, Task<string>>? toggleSignalLossAsync,
        Func<string, JsonElement, CancellationToken, Task<(bool Ok, string? Message, object? Data)>> executeActionAsync,
        Func<ValueTask> disposeAsync) : IManagedSimulator, IAsyncDisposable
    {
        public string Id { get; } = id;
        public SimulatorProtocol Protocol { get; } = protocol;
        public string BindAddress => getBindAddress();
        public int Port => getPort();
        public bool IsListening => getIsListening();
        public int ConnectedClientCount => getClients();
        public int ExtraLatencyMs => getExtraLatencyMs();
        public ProtocolWireLog WireLog { get; } = wireLog;
        public FaultInjector Faults { get; } = faults;
        public Func<int, CancellationToken, Task<string>>? ToggleSignalLossAsync { get; } = toggleSignalLossAsync;
        public string GetStatusSummary() => getStatusSummary();
        public object GetStateSnapshot() => getStateSnapshot();
        public Task StartAsync(CancellationToken ct) => startAsync(ct);
        public Task DropAsync(CancellationToken ct) => dropAsync(ct);
        public int ToggleHighLatency(int extraDelayMs) => toggleHighLatency(extraDelayMs);
        public int SetExtraLatency(int extraDelayMs) => setExtraLatency(extraDelayMs);
        public Task<(bool Ok, string? Message, object? Data)> ExecuteActionAsync(string action, JsonElement body, CancellationToken ct) =>
            executeActionAsync(action, body, ct);
        public ValueTask DisposeAsync() => disposeAsync();
    }
}
