using System.Net;
using Broadcast.Protocols.HyperDeck;
using Broadcast.Protocols.Swp08;
using Broadcast.Protocols.TslUmd;
using Broadcast.Protocols.Videohub;
using Broadcast.Simulators.Profiles;

namespace Broadcast.Simulators;

public sealed class SimulatorHostManager : IAsyncDisposable
{
    private readonly List<ManagedInstance> _instances;

    private SimulatorHostManager(List<ManagedInstance> instances)
    {
        _instances = instances;
    }

    public IReadOnlyList<IManagedSimulator> Instances => _instances;

    public static SimulatorHostManager FromScenario(SimulatorScenario scenario, IPAddress? bindAddress = null)
    {
        ArgumentNullException.ThrowIfNull(scenario);

        var instances = new List<ManagedInstance>(scenario.Devices.Count);
        foreach (var device in scenario.Devices)
        {
            instances.Add(CreateManagedInstance(device, bindAddress));
        }

        return new SimulatorHostManager(instances);
    }

    public async Task StartAllAsync(CancellationToken cancellationToken = default)
    {
        foreach (var instance in _instances)
        {
            await instance.StartAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task DropAllAsync(CancellationToken cancellationToken = default)
    {
        foreach (var instance in _instances)
        {
            await instance.DropAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public int ToggleHighLatencyAll(int extraDelayMs = 400)
    {
        var active = 0;
        foreach (var instance in _instances)
        {
            active = instance.ToggleHighLatency(extraDelayMs);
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

    private ManagedInstance? FindInstance(string deviceId) =>
        _instances.FirstOrDefault(i => string.Equals(i.Id, deviceId, StringComparison.OrdinalIgnoreCase));

    public async Task<IReadOnlyList<(string Id, string Status)>> ToggleVideohubSignalLossAsync(
        int inputIndex = 0,
        CancellationToken cancellationToken = default)
    {
        var results = new List<(string Id, string Status)>();
        foreach (var instance in _instances)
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
        foreach (var instance in _instances)
        {
            await instance.DisposeAsync().ConfigureAwait(false);
        }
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
                    getPort: () => sim.Port,
                    getIsListening: () => sim.IsListening,
                    getClients: () => sim.ConnectedClientCount,
                    getStatusSummary: () =>
                        $"Routes={sim.GetRoutingSnapshot().Count}, Clients={sim.ConnectedClientCount}, ExtraDelay={sim.Faults.ExtraLatencyMs}ms",
                    getExtraLatencyMs: () => sim.Faults.ExtraLatencyMs,
                    startAsync: ct => sim.StartListeningAsync(ct),
                    dropAsync: _ => sim.StopListeningAndDropClientsAsync(),
                    toggleHighLatency: ms => sim.Faults.ToggleHighLatency(ms),
                    setExtraLatency: ms => sim.Faults.SetExtraLatency(ms),
                    toggleSignalLossAsync: (idx, ct) => sim.ToggleInputSignalLossAsync(idx, ct),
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
                    getPort: () => sim.Port,
                    getIsListening: () => sim.IsListening,
                    getClients: () => sim.ConnectedClientCount,
                    getStatusSummary: () =>
                        $"Routes={sim.GetRoutingSnapshot().Count}, Clients={sim.ConnectedClientCount}, ExtraDelay={sim.Faults.ExtraLatencyMs}ms",
                    getExtraLatencyMs: () => sim.Faults.ExtraLatencyMs,
                    startAsync: ct => sim.StartListeningAsync(ct),
                    dropAsync: ct => sim.StopListeningAndDropClientsAsync(ct),
                    toggleHighLatency: ms => sim.Faults.ToggleHighLatency(ms),
                    setExtraLatency: ms => sim.Faults.SetExtraLatency(ms),
                    toggleSignalLossAsync: null,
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
                    getPort: () => sim.Port,
                    getIsListening: () => sim.IsListening,
                    getClients: () => sim.ConnectedClientCount,
                    getStatusSummary: () =>
                        $"Displays={sim.GetDisplaysSnapshot().Count}, Clients={sim.ConnectedClientCount}, ExtraDelay={sim.Faults.ExtraLatencyMs}ms",
                    getExtraLatencyMs: () => sim.Faults.ExtraLatencyMs,
                    startAsync: ct => sim.StartListeningAsync(ct),
                    dropAsync: ct => sim.StopListeningAndDropClientsAsync(ct),
                    toggleHighLatency: ms => sim.Faults.ToggleHighLatency(ms),
                    setExtraLatency: ms => sim.Faults.SetExtraLatency(ms),
                    toggleSignalLossAsync: null,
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
                    getPort: () => sim.Port,
                    getIsListening: () => sim.IsListening,
                    getClients: () => sim.ConnectedClientCount,
                    getStatusSummary: () =>
                        $"Routes={sim.GetRoutingSnapshot().Count}, Clients={sim.ConnectedClientCount}, ExtraDelay={sim.Faults.ExtraLatencyMs}ms",
                    getExtraLatencyMs: () => sim.Faults.ExtraLatencyMs,
                    startAsync: ct => sim.StartListeningAsync(ct),
                    dropAsync: ct => sim.StopListeningAndDropClientsAsync(ct),
                    toggleHighLatency: ms => sim.Faults.ToggleHighLatency(ms),
                    setExtraLatency: ms => sim.Faults.SetExtraLatency(ms),
                    toggleSignalLossAsync: null,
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
                    getPort: () => sim.Port,
                    getIsListening: () => sim.IsListening,
                    getClients: () => sim.ConnectedClientCount,
                    getStatusSummary: () => sim.GetStatusSummary(),
                    getExtraLatencyMs: () => sim.Faults.ExtraLatencyMs,
                    startAsync: ct => sim.StartListeningAsync(ct),
                    dropAsync: _ => sim.StopListeningAndDropClientsAsync(),
                    toggleHighLatency: ms => sim.Faults.ToggleHighLatency(ms),
                    setExtraLatency: ms => sim.Faults.SetExtraLatency(ms),
                    toggleSignalLossAsync: null,
                    disposeAsync: () => sim.DisposeAsync());
            }

            default:
                throw new NotSupportedException($"Unsupported protocol '{profile.Protocol}'.");
        }
    }

    public interface IManagedSimulator
    {
        string Id { get; }
        SimulatorProtocol Protocol { get; }
        int Port { get; }
        bool IsListening { get; }
        int ConnectedClientCount { get; }
        int ExtraLatencyMs { get; }
        string GetStatusSummary();
    }

    private sealed class ManagedInstance(
        string id,
        SimulatorProtocol protocol,
        Func<int> getPort,
        Func<bool> getIsListening,
        Func<int> getClients,
        Func<string> getStatusSummary,
        Func<int> getExtraLatencyMs,
        Func<CancellationToken, Task> startAsync,
        Func<CancellationToken, Task> dropAsync,
        Func<int, int> toggleHighLatency,
        Func<int, int> setExtraLatency,
        Func<int, CancellationToken, Task<string>>? toggleSignalLossAsync,
        Func<ValueTask> disposeAsync) : IManagedSimulator, IAsyncDisposable
    {
        public string Id { get; } = id;
        public SimulatorProtocol Protocol { get; } = protocol;
        public int Port => getPort();
        public bool IsListening => getIsListening();
        public int ConnectedClientCount => getClients();
        public int ExtraLatencyMs => getExtraLatencyMs();
        public Func<int, CancellationToken, Task<string>>? ToggleSignalLossAsync { get; } = toggleSignalLossAsync;
        public string GetStatusSummary() => getStatusSummary();
        public Task StartAsync(CancellationToken ct) => startAsync(ct);
        public Task DropAsync(CancellationToken ct) => dropAsync(ct);
        public int ToggleHighLatency(int extraDelayMs) => toggleHighLatency(extraDelayMs);
        public int SetExtraLatency(int extraDelayMs) => setExtraLatency(extraDelayMs);
        public ValueTask DisposeAsync() => disposeAsync();
    }
}
