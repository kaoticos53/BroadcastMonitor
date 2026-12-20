using Broadcast.Protocols.Videohub;
using Broadcast.Simulators;

var port = VideohubConstants.DefaultPort;
for (var i = 0; i < args.Length - 1; i++)
{
    if (string.Equals(args[i], "--port", StringComparison.OrdinalIgnoreCase) &&
        int.TryParse(args[i + 1], out var parsedPort))
    {
        port = parsedPort;
    }
}

await using var simulator = new VideohubTcpSimulator(port: port, inputCount: 8, outputCount: 8);
await simulator.StartListeningAsync();

Console.WriteLine($"Blackmagic Videohub TCP Simulator listening on 127.0.0.1:{simulator.Port}");
Console.WriteLine("Controls: [D] Drop connections & stop listening | [R] Resume listening | [S] Status | [Q] Quit");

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
            await simulator.StopListeningAndDropClientsAsync();
            Console.WriteLine($"[{DateTimeOffset.Now:HH:mm:ss}] Connection dropped. Listener stopped.");
            break;

        case ConsoleKey.R:
            await simulator.StartListeningAsync();
            Console.WriteLine($"[{DateTimeOffset.Now:HH:mm:ss}] Resumed listening on 127.0.0.1:{simulator.Port}.");
            break;

        case ConsoleKey.S:
            var routes = string.Join(", ", simulator.GetRoutingSnapshot().OrderBy(r => r.Key).Select(r => $"OUT{r.Key + 1}<-IN{r.Value + 1}"));
            Console.WriteLine($"[{DateTimeOffset.Now:HH:mm:ss}] Listening={simulator.IsListening} Clients={simulator.ConnectedClientCount} Routes=[{routes}]");
            break;

        case ConsoleKey.Q:
            Console.WriteLine("Stopping simulator...");
            return;
    }
}
