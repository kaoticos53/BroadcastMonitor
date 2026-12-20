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

    public static SimulatorHostManager FromScenario(SimulatorScenario scenario)
    {
        ArgumentNullException.ThrowIfNull(scenario);

        var instances = new List<ManagedInstance>(scenario.Devices.Count);
        foreach (var device in scenario.Devices)
        {
            instances.Add(CreateManagedInstance(device));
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

    public async ValueTask DisposeAsync()
    {
        foreach (var instance in _instances)
        {
            await instance.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static ManagedInstance CreateManagedInstance(ResolvedScenarioDevice device)
    {
        var profile = device.Profile;
        switch (profile.Protocol)
        {
            case SimulatorProtocol.Videohub:
            {
                var opts = profile.Videohub ?? new VideohubProfileOptions();
                var port = device.Port >= 0 ? device.Port : VideohubConstants.DefaultPort;
                var sim = new VideohubTcpSimulator(opts, port);
                return new ManagedInstance(
                    id: device.Id,
                    protocol: SimulatorProtocol.Videohub,
                    getPort: () => sim.Port,
                    getIsListening: () => sim.IsListening,
                    getClients: () => sim.ConnectedClientCount,
                    getStatusSummary: () =>
                        $"Routes={sim.GetRoutingSnapshot().Count}, Clients={sim.ConnectedClientCount}",
                    startAsync: ct => sim.StartListeningAsync(ct),
                    dropAsync: _ => sim.StopListeningAndDropClientsAsync(),
                    disposeAsync: () => sim.DisposeAsync());
            }

            case SimulatorProtocol.Swp08:
            {
                var opts = profile.Swp08 ?? new Swp08ProfileOptions();
                var port = device.Port >= 0 ? device.Port : Swp08Constants.DefaultPort;
                var sim = new Swp08TcpSimulator(opts, port);
                return new ManagedInstance(
                    id: device.Id,
                    protocol: SimulatorProtocol.Swp08,
                    getPort: () => sim.Port,
                    getIsListening: () => sim.IsListening,
                    getClients: () => sim.ConnectedClientCount,
                    getStatusSummary: () =>
                        $"Routes={sim.GetRoutingSnapshot().Count}, Clients={sim.ConnectedClientCount}",
                    startAsync: ct => sim.StartListeningAsync(ct),
                    dropAsync: ct => sim.StopListeningAndDropClientsAsync(ct),
                    disposeAsync: () => sim.DisposeAsync());
            }

            case SimulatorProtocol.TslUmd:
            {
                var opts = profile.TslUmd ?? new TslUmdProfileOptions();
                var port = device.Port >= 0 ? device.Port : TslUmdConstants.DefaultPort;
                var sim = new TslUmdSimulator(opts, port);
                return new ManagedInstance(
                    id: device.Id,
                    protocol: SimulatorProtocol.TslUmd,
                    getPort: () => sim.Port,
                    getIsListening: () => sim.IsListening,
                    getClients: () => sim.ConnectedClientCount,
                    getStatusSummary: () =>
                        $"Displays={sim.GetDisplaysSnapshot().Count}, Clients={sim.ConnectedClientCount}",
                    startAsync: ct => sim.StartListeningAsync(ct),
                    dropAsync: ct => sim.StopListeningAndDropClientsAsync(ct),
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
        string GetStatusSummary();
    }

    private sealed class ManagedInstance(
        string id,
        SimulatorProtocol protocol,
        Func<int> getPort,
        Func<bool> getIsListening,
        Func<int> getClients,
        Func<string> getStatusSummary,
        Func<CancellationToken, Task> startAsync,
        Func<CancellationToken, Task> dropAsync,
        Func<ValueTask> disposeAsync) : IManagedSimulator, IAsyncDisposable
    {
        public string Id { get; } = id;
        public SimulatorProtocol Protocol { get; } = protocol;
        public int Port => getPort();
        public bool IsListening => getIsListening();
        public int ConnectedClientCount => getClients();
        public string GetStatusSummary() => getStatusSummary();
        public Task StartAsync(CancellationToken ct) => startAsync(ct);
        public Task DropAsync(CancellationToken ct) => dropAsync(ct);
        public ValueTask DisposeAsync() => disposeAsync();
    }
}
