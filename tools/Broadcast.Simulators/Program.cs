using System.Net;
using Broadcast.Core;
using Broadcast.Protocols.EmberPlus;
using Broadcast.Protocols.Swp08;
using Broadcast.Protocols.TslUmd;
using Broadcast.Protocols.Videohub;
using Broadcast.Simulators;
using Broadcast.Simulators.Profiles;

string? profilePath = null;
string? presetName = null;
string? scenarioPath = null;
var protocol = "videohub";
int? portArg = null;
int? controlPortArg = null;
var inputs = 8;
var outputs = 8;
var tslVersion = TslUmdVersion.V50;
var tslTransport = "udp";
var bindArg = Environment.GetEnvironmentVariable("SIMULATOR_BIND_ADDRESS");

for (var i = 0; i < args.Length - 1; i++)
{
    var flag = args[i];
    var value = args[i + 1];

    if (string.Equals(flag, "--profile", StringComparison.OrdinalIgnoreCase))
    {
        profilePath = value.Trim();
    }
    else if (string.Equals(flag, "--bind", StringComparison.OrdinalIgnoreCase))
    {
        bindArg = value.Trim();
    }
    else if (string.Equals(flag, "--preset", StringComparison.OrdinalIgnoreCase))
    {
        presetName = value.Trim();
    }
    else if (string.Equals(flag, "--scenario", StringComparison.OrdinalIgnoreCase))
    {
        scenarioPath = value.Trim();
    }
    else if (string.Equals(flag, "--protocol", StringComparison.OrdinalIgnoreCase))
    {
        protocol = value.Trim().ToLowerInvariant();
    }
    else if (string.Equals(flag, "--port", StringComparison.OrdinalIgnoreCase) && int.TryParse(value, out var p))
    {
        portArg = p;
    }
    else if (string.Equals(flag, "--control-port", StringComparison.OrdinalIgnoreCase) && int.TryParse(value, out var cp))
    {
        controlPortArg = cp;
    }
    else if (string.Equals(flag, "--inputs", StringComparison.OrdinalIgnoreCase) && int.TryParse(value, out var ins) && ins > 0)
    {
        inputs = ins;
    }
    else if (string.Equals(flag, "--outputs", StringComparison.OrdinalIgnoreCase) && int.TryParse(value, out var outs) && outs > 0)
    {
        outputs = outs;
    }
    else if (string.Equals(flag, "--version", StringComparison.OrdinalIgnoreCase))
    {
        tslVersion = string.Equals(value.Trim(), "3.1", StringComparison.OrdinalIgnoreCase)
            ? TslUmdVersion.V31
            : TslUmdVersion.V50;
    }
    else if (string.Equals(flag, "--transport", StringComparison.OrdinalIgnoreCase))
    {
        tslTransport = value.Trim().ToLowerInvariant();
    }
}

var daemonMode = args.Any(a => string.Equals(a, "--daemon", StringComparison.OrdinalIgnoreCase));
var bindAddress = string.IsNullOrWhiteSpace(bindArg)
    ? IPAddress.Loopback
    : IPAddress.Parse(bindArg.Trim());

if (daemonMode)
{
    await using var manager = !string.IsNullOrWhiteSpace(scenarioPath)
        ? SimulatorHostManager.FromScenario(SimulatorScenarioLoader.LoadFromFile(scenarioPath), bindAddress)
        : SimulatorHostManager.CreateEmpty();

    if (manager.Instances.Count > 0)
    {
        await manager.StartAllAsync();
    }

    var controlPort = controlPortArg is > 0 ? controlPortArg.Value : 8099;
    await using var controlServer = new SimulatorControlHttpServer(manager, controlPort, bindAddress);
    await controlServer.StartAsync();

    Console.WriteLine($"Broadcast.Simulators daemon listening on http://{bindAddress}:{controlServer.Port}");
    Console.WriteLine("Controls: [S] Status | [Q] Quit");

    await RunInteractiveLoopAsync(
        onDrop: ct => manager.DropAllAsync(ct),
        onResume: ct => manager.StartAllAsync(ct),
        onStatus: () =>
        {
            Console.WriteLine($"[{DateTimeOffset.Now:HH:mm:ss}] Active instances: {manager.Instances.Count}");
            foreach (var inst in manager.Instances)
            {
                Console.WriteLine($"  [{inst.Id}] {inst.Protocol} {inst.BindAddress}:{inst.Port} Listening={inst.IsListening} {inst.GetStatusSummary()}");
            }
        });
    return;
}

if (!string.IsNullOrWhiteSpace(scenarioPath))
{
    var scenario = SimulatorScenarioLoader.LoadFromFile(scenarioPath);
    await using var manager = SimulatorHostManager.FromScenario(scenario, bindAddress);
    await manager.StartAllAsync();

    SimulatorControlHttpServer? controlServer = null;
    if (controlPortArg is > 0)
    {
        controlServer = new SimulatorControlHttpServer(manager, controlPortArg.Value, bindAddress);
        await controlServer.StartAsync();
    }
    await using var controlDispose = controlServer;

    Console.WriteLine($"Scenario '{scenario.Name}' ({manager.Instances.Count} devices) started:");
    foreach (var inst in manager.Instances)
    {
        Console.WriteLine($"  [{inst.Id}] {inst.Protocol} listening on {bindAddress}:{inst.Port}");
    }
    if (controlServer is not null)
    {
        Console.WriteLine($"  [control] HTTP API listening on http://{bindAddress}:{controlServer.Port}");
    }
    Console.WriteLine("Controls: [D] Drop all | [R] Resume all | [F] Toggle SDI loss | [L] Toggle +400ms latency | [S] Status | [Q] Quit");

    await RunInteractiveLoopAsync(
        onDrop: ct => manager.DropAllAsync(ct),
        onResume: ct => manager.StartAllAsync(ct),
        onStatus: () =>
        {
            foreach (var inst in manager.Instances)
            {
                Console.WriteLine($"[{DateTimeOffset.Now:HH:mm:ss}] [{inst.Id}] Listening={inst.IsListening} Port={inst.Port} {inst.GetStatusSummary()}");
            }
        },
        onExtraKey: async key =>
        {
            if (key == ConsoleKey.L)
            {
                var delay = manager.ToggleHighLatencyAll();
                Console.WriteLine($"[{DateTimeOffset.Now:HH:mm:ss}] High latency extra delay: {delay}ms.");
            }
            else if (key == ConsoleKey.F)
            {
                var results = await manager.ToggleVideohubSignalLossAsync(0);
                foreach (var (id, status) in results)
                {
                    Console.WriteLine($"[{DateTimeOffset.Now:HH:mm:ss}] [{id}] Input 1 status -> {status}.");
                }
            }
        });
    return;
}

if (!string.IsNullOrWhiteSpace(profilePath) || !string.IsNullOrWhiteSpace(presetName))
{
    var profile = !string.IsNullOrWhiteSpace(profilePath)
        ? SimulatorProfileLoader.LoadFromFile(profilePath)
        : SimulatorPresetCatalog.Get(presetName!);
    var effectivePort = portArg ?? profile.Port;

    switch (profile.Protocol)
    {
        case SimulatorProtocol.Videohub:
        {
            var opts = profile.Videohub ?? new VideohubProfileOptions();
            await using var sim = new VideohubTcpSimulator(opts, effectivePort > 0 ? effectivePort : VideohubConstants.DefaultPort, bindAddress, profile.Faults);
            await RunVideohubInstanceAsync(sim, opts.VideoInputs, opts.VideoOutputs, bindAddress, profile.Name);
            break;
        }
        case SimulatorProtocol.Swp08:
        {
            var opts = profile.Swp08 ?? new Swp08ProfileOptions();
            await using var sim = new Swp08TcpSimulator(opts, effectivePort > 0 ? effectivePort : Swp08Constants.DefaultPort, bindAddress, profile.Faults);
            await RunSwp08InstanceAsync(sim, opts.InputCount, opts.OutputCount, bindAddress, profile.Name);
            break;
        }
        case SimulatorProtocol.TslUmd:
        {
            var opts = profile.TslUmd ?? new TslUmdProfileOptions();
            await using var sim = new TslUmdSimulator(opts, effectivePort > 0 ? effectivePort : TslUmdConstants.DefaultPort, bindAddress, profile.Faults);
            await RunTslUmdInstanceAsync(sim, opts.ParsedVersion, opts.UseTcp, bindAddress, profile.Name);
            break;
        }
        case SimulatorProtocol.Nmos:
        {
            var opts = profile.Nmos ?? new NmosProfileOptions();
            await using var sim = new NmosHttpSimulator(opts, effectivePort > 0 ? effectivePort : NmosHttpSimulator.DefaultPort, bindAddress, profile.Faults);
            await RunNmosInstanceAsync(sim, opts.SenderCount, opts.ReceiverCount, bindAddress, profile.Name);
            break;
        }
    }
    return;
}

switch (protocol)
{
    case "videohub":
        await RunVideohubAsync(portArg ?? VideohubConstants.DefaultPort, inputs, outputs, bindAddress);
        break;

    case "swp08":
        await RunSwp08Async(portArg ?? Swp08Constants.DefaultPort, inputs, outputs, bindAddress);
        break;

    case "tslumd":
        await RunTslUmdAsync(portArg ?? TslUmdConstants.DefaultPort, tslVersion, useTcp: tslTransport == "tcp", bindAddress);
        break;

    case "nmos":
        await RunNmosAsync(portArg ?? NmosHttpSimulator.DefaultPort, inputs, outputs, bindAddress);
        break;

    case "snmp":
        await RunSnmpAsync(portArg ?? SnmpAgentSimulator.DefaultSimulatedPort, profilePath ?? "generic-mib2.json", bindAddress);
        break;

    case "emberplus":
        await RunEmberPlusAsync(portArg ?? S101Constants.DefaultPort, bindAddress);
        break;

    default:
        Console.Error.WriteLine($"Unknown protocol '{protocol}'. Supported: videohub, swp08, tslumd, nmos, snmp, emberplus.");
        Environment.ExitCode = 1;
        break;
}

static async Task RunVideohubAsync(int port, int inputs, int outputs, IPAddress bindAddress)
{
    await using var simulator = new VideohubTcpSimulator(port: port, inputCount: inputs, outputCount: outputs, bindAddress: bindAddress);
    await RunVideohubInstanceAsync(simulator, inputs, outputs, bindAddress);
}

static async Task RunVideohubInstanceAsync(VideohubTcpSimulator simulator, int inputs, int outputs, IPAddress bindAddress, string? label = null)
{
    await simulator.StartListeningAsync();

    var title = string.IsNullOrWhiteSpace(label) ? $"Blackmagic Videohub TCP Simulator ({inputs}x{outputs})" : $"{label} ({inputs}x{outputs})";
    Console.WriteLine($"{title} listening on {bindAddress}:{simulator.Port}");
    Console.WriteLine("Controls: [D] Drop & stop | [R] Resume | [F] Toggle SDI loss | [L] Toggle +400ms latency | [S] Status | [Q] Quit");

    await RunInteractiveLoopAsync(
        onDrop: _ => simulator.StopListeningAndDropClientsAsync(),
        onResume: ct => simulator.StartListeningAsync(ct),
        onStatus: () =>
        {
            var routes = string.Join(", ", simulator.GetRoutingSnapshot().OrderBy(r => r.Key).Select(r => $"OUT{r.Key + 1}<-IN{r.Value + 1}"));
            Console.WriteLine($"[{DateTimeOffset.Now:HH:mm:ss}] Listening={simulator.IsListening} Clients={simulator.ConnectedClientCount} ExtraDelay={simulator.Faults.ExtraLatencyMs}ms Routes=[{routes}]");
        },
        onExtraKey: async key =>
        {
            if (key == ConsoleKey.F)
            {
                var status = await simulator.ToggleInputSignalLossAsync(0);
                Console.WriteLine($"[{DateTimeOffset.Now:HH:mm:ss}] Input 1 SDI status -> {status}.");
            }
            else if (key == ConsoleKey.L)
            {
                var delay = simulator.Faults.ToggleHighLatency();
                Console.WriteLine($"[{DateTimeOffset.Now:HH:mm:ss}] High latency extra delay: {delay}ms.");
            }
        });
}

static async Task RunSwp08Async(int port, int inputs, int outputs, IPAddress bindAddress)
{
    await using var simulator = new Swp08TcpSimulator(port: port, inputCount: inputs, outputCount: outputs, bindAddress: bindAddress);
    await RunSwp08InstanceAsync(simulator, inputs, outputs, bindAddress);
}

static async Task RunSwp08InstanceAsync(Swp08TcpSimulator simulator, int inputs, int outputs, IPAddress bindAddress, string? label = null)
{
    await simulator.StartListeningAsync();

    var title = string.IsNullOrWhiteSpace(label) ? $"Pro-Bel SW-P-08 TCP Simulator ({inputs}x{outputs})" : $"{label} ({inputs}x{outputs})";
    Console.WriteLine($"{title} listening on {bindAddress}:{simulator.Port}");
    Console.WriteLine("Controls: [D] Drop & stop | [R] Resume | [L] Toggle +400ms latency | [S] Status | [Q] Quit");

    await RunInteractiveLoopAsync(
        onDrop: _ => simulator.StopListeningAndDropClientsAsync(),
        onResume: ct => simulator.StartListeningAsync(ct),
        onStatus: () =>
        {
            var routes = string.Join(", ", simulator.GetRoutingSnapshot()
                .OrderBy(r => r.Key.Destination)
                .Select(r => $"OUT{r.Key.Destination + 1}<-IN{r.Value + 1}"));
            Console.WriteLine($"[{DateTimeOffset.Now:HH:mm:ss}] Listening={simulator.IsListening} Clients={simulator.ConnectedClientCount} ExtraDelay={simulator.Faults.ExtraLatencyMs}ms Routes=[{routes}]");
        },
        onExtraKey: key =>
        {
            if (key == ConsoleKey.L)
            {
                var delay = simulator.Faults.ToggleHighLatency();
                Console.WriteLine($"[{DateTimeOffset.Now:HH:mm:ss}] High latency extra delay: {delay}ms.");
            }

            return Task.CompletedTask;
        });
}

static async Task RunTslUmdAsync(int port, TslUmdVersion version, bool useTcp, IPAddress bindAddress)
{
    var useDleStx = version == TslUmdVersion.V50 && useTcp;
    await using var simulator = new TslUmdSimulator(port: port, useTcp: useTcp, version: version, useDleStx: useDleStx, bindAddress: bindAddress);
    await RunTslUmdInstanceAsync(simulator, version, useTcp, bindAddress);
}

static async Task RunSnmpAsync(int port, string profileFile, IPAddress bindAddress)
{
    var opts = new SnmpProfileOptions { ProfilePath = profileFile };
    await using var simulator = new SnmpAgentSimulator(opts, port, bindAddress);
    await simulator.StartListeningAsync();

    Console.WriteLine($"SNMPv2c Agent Simulator ({profileFile}) listening on {bindAddress}:{simulator.Port}");
    Console.WriteLine("Controls: [D] Drop & stop | [R] Resume | [L] Toggle +400ms latency | [Q] Quit");

    await RunInteractiveLoopAsync(
        onDrop: ct => simulator.StopListeningAndDropClientsAsync(ct),
        onResume: ct => simulator.StartListeningAsync(ct),
        onStatus: () => Console.WriteLine($"[{DateTimeOffset.Now:HH:mm:ss}] Listening={simulator.IsListening} Port={simulator.Port}"),
        onExtraKey: key =>
        {
            if (key == ConsoleKey.L)
            {
                var delay = simulator.Faults.ToggleHighLatency();
                Console.WriteLine($"[{DateTimeOffset.Now:HH:mm:ss}] High latency extra delay: {delay}ms.");
            }
            return Task.CompletedTask;
        });
}

static async Task RunEmberPlusAsync(int port, IPAddress bindAddress)
{
    await using var simulator = new EmberPlusTcpSimulator(port: port, bindAddress: bindAddress);
    await simulator.StartListeningAsync();

    Console.WriteLine($"Ember+ TCP Simulator (S101/Glow) listening on {bindAddress}:{simulator.Port}");
    Console.WriteLine("Controls: [D] Drop & stop | [R] Resume | [L] Toggle +400ms latency | [Q] Quit");

    await RunInteractiveLoopAsync(
        onDrop: ct => simulator.StopListeningAndDropClientsAsync(ct),
        onResume: ct => simulator.StartListeningAsync(ct),
        onStatus: () => Console.WriteLine($"[{DateTimeOffset.Now:HH:mm:ss}] Listening={simulator.IsListening} Clients={simulator.ConnectedClientCount}"),
        onExtraKey: key =>
        {
            if (key == ConsoleKey.L)
            {
                var delay = simulator.Faults.ToggleHighLatency();
                Console.WriteLine($"[{DateTimeOffset.Now:HH:mm:ss}] High latency extra delay: {delay}ms.");
            }
            return Task.CompletedTask;
        });
}

static async Task RunNmosAsync(int port, int senders, int receivers, IPAddress bindAddress)
{
    await using var simulator = new NmosHttpSimulator(port: port, senderCount: senders, receiverCount: receivers, bindAddress: bindAddress);
    await RunNmosInstanceAsync(simulator, senders, receivers, bindAddress);
}

static async Task RunNmosInstanceAsync(NmosHttpSimulator simulator, int senders, int receivers, IPAddress bindAddress, string? label = null)
{
    await simulator.StartListeningAsync();

    var title = string.IsNullOrWhiteSpace(label) ? $"AMWA NMOS HTTP Simulator ({senders}x{receivers})" : $"{label} ({senders}x{receivers})";
    Console.WriteLine($"{title} listening on http://{bindAddress}:{simulator.Port}/x-nmos/query/{simulator.QueryApiVersion}/");
    Console.WriteLine("Controls: [D] Drop & stop | [R] Resume | [A] Add dynamic sender | [L] Toggle +400ms latency | [S] Status | [Q] Quit");

    var dynamicCounter = senders + 1;
    await RunInteractiveLoopAsync(
        onDrop: ct => simulator.StopListeningAndDropClientsAsync(ct),
        onResume: ct => simulator.StartListeningAsync(ct),
        onStatus: () =>
        {
            var routes = string.Join(", ", simulator.GetRoutingSnapshot()
                .OrderBy(r => r.Key)
                .Select(r => $"RX{r.Key + 1}<-TX{r.Value + 1}"));
            Console.WriteLine($"[{DateTimeOffset.Now:HH:mm:ss}] Listening={simulator.IsListening} ExtraDelay={simulator.Faults.ExtraLatencyMs}ms Routes=[{routes}]");
        },
        onExtraKey: key =>
        {
            if (key == ConsoleKey.A)
            {
                var added = simulator.AddDynamicSender($"DYN CAM {dynamicCounter++}");
                Console.WriteLine($"[{DateTimeOffset.Now:HH:mm:ss}] Added dynamic sender '{added.Label}' ({added.Id}).");
            }
            else if (key == ConsoleKey.L)
            {
                var delay = simulator.Faults.ToggleHighLatency();
                Console.WriteLine($"[{DateTimeOffset.Now:HH:mm:ss}] High latency extra delay: {delay}ms.");
            }

            return Task.CompletedTask;
        });
}

static async Task RunTslUmdInstanceAsync(TslUmdSimulator simulator, TslUmdVersion version, bool useTcp, IPAddress bindAddress, string? label = null)
{
    await simulator.StartListeningAsync();

    var transportName = useTcp ? "TCP" : "UDP";
    var title = string.IsNullOrWhiteSpace(label) ? $"TSL UMD {version} {transportName} Simulator" : $"{label} ({version} {transportName})";
    Console.WriteLine($"{title} listening on {bindAddress}:{simulator.Port}");
    Console.WriteLine("Controls: [D] Drop & stop | [R] Resume | [T] Send test UMD | [L] Toggle +400ms latency | [S] Status | [Q] Quit");

    var testCounter = 0;
    await RunInteractiveLoopAsync(
        onDrop: _ => simulator.StopListeningAndDropClientsAsync(),
        onResume: ct => simulator.StartListeningAsync(ct),
        onStatus: () =>
        {
            var displays = string.Join(", ", simulator.GetDisplaysSnapshot()
                .Select(d => $"S{d.Screen}:#{d.Index}='{d.Text}'({d.LeftTally}/{d.RightTally})"));
            Console.WriteLine($"[{DateTimeOffset.Now:HH:mm:ss}] Listening={simulator.IsListening} Clients={simulator.ConnectedClientCount} ExtraDelay={simulator.Faults.ExtraLatencyMs}ms Displays=[{displays}]");
        },
        onExtraKey: async key =>
        {
            if (key == ConsoleKey.T)
            {
                var idx = (++testCounter) % 8;
                await simulator.SendUpdateAsync(new UmdUpdate(idx, $"SIM CAM {idx + 1}", TallyState.Green, TallyState.Red, TallyState.Off));
                Console.WriteLine($"[{DateTimeOffset.Now:HH:mm:ss}] Sent test UMD index {idx}.");
            }
            else if (key == ConsoleKey.L)
            {
                var delay = simulator.Faults.ToggleHighLatency();
                Console.WriteLine($"[{DateTimeOffset.Now:HH:mm:ss}] High latency extra delay: {delay}ms.");
            }
        });
}

static async Task RunInteractiveLoopAsync(
    Func<CancellationToken, Task> onDrop,
    Func<CancellationToken, Task> onResume,
    Action onStatus,
    Func<ConsoleKey, Task>? onExtraKey = null)
{
    if (Console.IsInputRedirected)
    {
        using var shutdownCts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            shutdownCts.Cancel();
        };

        try
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, shutdownCts.Token);
        }
        catch (OperationCanceledException)
        {
            // Graceful exit.
        }

        return;
    }

    while (true)
    {
        var key = Console.ReadKey(intercept: true).Key;

        switch (key)
        {
            case ConsoleKey.D:
                await onDrop(CancellationToken.None);
                Console.WriteLine($"[{DateTimeOffset.Now:HH:mm:ss}] Connection dropped. Listener stopped.");
                break;

            case ConsoleKey.R:
                await onResume(CancellationToken.None);
                Console.WriteLine($"[{DateTimeOffset.Now:HH:mm:ss}] Resumed listening.");
                break;

            case ConsoleKey.S:
                onStatus();
                break;

            case ConsoleKey.Q:
                Console.WriteLine("Stopping simulator...");
                return;

            default:
                if (onExtraKey is not null)
                {
                    await onExtraKey(key);
                }
                break;
        }
    }
}
