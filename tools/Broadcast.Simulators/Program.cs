using Broadcast.Core;
using Broadcast.Protocols.Swp08;
using Broadcast.Protocols.TslUmd;
using Broadcast.Protocols.Videohub;
using Broadcast.Simulators;

var protocol = "videohub";
int? portArg = null;
var inputs = 8;
var outputs = 8;
var tslVersion = TslUmdVersion.V50;
var tslTransport = "udp";

for (var i = 0; i < args.Length - 1; i++)
{
    var flag = args[i];
    var value = args[i + 1];

    if (string.Equals(flag, "--protocol", StringComparison.OrdinalIgnoreCase))
    {
        protocol = value.Trim().ToLowerInvariant();
    }
    else if (string.Equals(flag, "--port", StringComparison.OrdinalIgnoreCase) && int.TryParse(value, out var p))
    {
        portArg = p;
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

switch (protocol)
{
    case "videohub":
        await RunVideohubAsync(portArg ?? VideohubConstants.DefaultPort, inputs, outputs);
        break;

    case "swp08":
        await RunSwp08Async(portArg ?? Swp08Constants.DefaultPort, inputs, outputs);
        break;

    case "tslumd":
        await RunTslUmdAsync(portArg ?? TslUmdConstants.DefaultPort, tslVersion, useTcp: tslTransport == "tcp");
        break;

    default:
        Console.Error.WriteLine($"Unknown protocol '{protocol}'. Supported: videohub, swp08, tslumd.");
        Environment.ExitCode = 1;
        break;
}

static async Task RunVideohubAsync(int port, int inputs, int outputs)
{
    await using var simulator = new VideohubTcpSimulator(port: port, inputCount: inputs, outputCount: outputs);
    await simulator.StartListeningAsync();

    Console.WriteLine($"Blackmagic Videohub TCP Simulator ({inputs}x{outputs}) listening on 127.0.0.1:{simulator.Port}");
    Console.WriteLine("Controls: [D] Drop connections & stop listening | [R] Resume listening | [S] Status | [Q] Quit");

    await RunInteractiveLoopAsync(
        onDrop: _ => simulator.StopListeningAndDropClientsAsync(),
        onResume: ct => simulator.StartListeningAsync(ct),
        onStatus: () =>
        {
            var routes = string.Join(", ", simulator.GetRoutingSnapshot().OrderBy(r => r.Key).Select(r => $"OUT{r.Key + 1}<-IN{r.Value + 1}"));
            Console.WriteLine($"[{DateTimeOffset.Now:HH:mm:ss}] Listening={simulator.IsListening} Clients={simulator.ConnectedClientCount} Routes=[{routes}]");
        });
}

static async Task RunSwp08Async(int port, int inputs, int outputs)
{
    await using var simulator = new Swp08TcpSimulator(port: port, inputCount: inputs, outputCount: outputs);
    await simulator.StartListeningAsync();

    Console.WriteLine($"Pro-Bel SW-P-08 TCP Simulator ({inputs}x{outputs}) listening on 127.0.0.1:{simulator.Port}");
    Console.WriteLine("Controls: [D] Drop connections & stop listening | [R] Resume listening | [S] Status | [Q] Quit");

    await RunInteractiveLoopAsync(
        onDrop: _ => simulator.StopListeningAndDropClientsAsync(),
        onResume: ct => simulator.StartListeningAsync(ct),
        onStatus: () =>
        {
            var routes = string.Join(", ", simulator.GetRoutingSnapshot()
                .OrderBy(r => r.Key.Destination)
                .Select(r => $"OUT{r.Key.Destination + 1}<-IN{r.Value + 1}"));
            Console.WriteLine($"[{DateTimeOffset.Now:HH:mm:ss}] Listening={simulator.IsListening} Clients={simulator.ConnectedClientCount} Routes=[{routes}]");
        });
}

static async Task RunTslUmdAsync(int port, TslUmdVersion version, bool useTcp)
{
    var useDleStx = version == TslUmdVersion.V50 && useTcp;
    await using var simulator = new TslUmdSimulator(port: port, useTcp: useTcp, version: version, useDleStx: useDleStx);
    await simulator.StartListeningAsync();

    var transportName = useTcp ? "TCP" : "UDP";
    Console.WriteLine($"TSL UMD {version} {transportName} Simulator listening on 127.0.0.1:{simulator.Port}");
    Console.WriteLine("Controls: [D] Drop & stop | [R] Resume | [T] Send test UMD | [S] Status | [Q] Quit");

    var testCounter = 0;
    await RunInteractiveLoopAsync(
        onDrop: _ => simulator.StopListeningAndDropClientsAsync(),
        onResume: ct => simulator.StartListeningAsync(ct),
        onStatus: () =>
        {
            var displays = string.Join(", ", simulator.GetDisplaysSnapshot()
                .Select(d => $"S{d.Screen}:#{d.Index}='{d.Text}'({d.LeftTally}/{d.RightTally})"));
            Console.WriteLine($"[{DateTimeOffset.Now:HH:mm:ss}] Listening={simulator.IsListening} Clients={simulator.ConnectedClientCount} Displays=[{displays}]");
        },
        onExtraKey: async key =>
        {
            if (key == ConsoleKey.T)
            {
                var idx = (++testCounter) % 8;
                await simulator.SendUpdateAsync(new UmdUpdate(idx, $"SIM CAM {idx + 1}", TallyState.Green, TallyState.Red, TallyState.Off));
                Console.WriteLine($"[{DateTimeOffset.Now:HH:mm:ss}] Sent test UMD index {idx}.");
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
