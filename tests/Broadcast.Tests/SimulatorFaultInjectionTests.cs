using System.Collections.Concurrent;
using System.Diagnostics;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Core;
using Broadcast.Drivers.Swp08;
using Broadcast.Drivers.TslUmd;
using Broadcast.Drivers.Videohub;
using Broadcast.Infrastructure.Messaging;
using Broadcast.Protocols.TslUmd;
using Broadcast.Simulators;
using Broadcast.Simulators.Profiles;
using Broadcast.Transports;

namespace Broadcast.Tests;

public sealed class SimulatorFaultInjectionTests
{
    private static string SimulatorsDir => Path.Combine(AppContext.BaseDirectory, "simulators");

    [Fact]
    public void SimulatorProfileLoader_ParsesAndValidatesFaultInjectionOptions()
    {
        var profile = SimulatorProfileLoader.LoadFromFile(Path.Combine(SimulatorsDir, "bmd-videohub-chaos.json"));
        Assert.NotNull(profile.Faults);
        Assert.Equal(80, profile.Faults!.ResponseDelayMs);
        Assert.Equal(20, profile.Faults.JitterMs);
        Assert.Equal(4, profile.Faults.FragmentWriteSize);
        Assert.Equal(2, profile.Faults.FragmentDelayMs);
        Assert.Equal(5, profile.Faults.NakEveryNCommands);
        Assert.Equal(0.0, profile.Faults.NakProbability);

        Assert.Throws<FormatException>(() =>
            SimulatorProfileLoader.ParseJson(
                """{"id":"bad1","protocol":"Videohub","port":9990,"faults":{"responseDelayMs":-1}}"""));

        Assert.Throws<FormatException>(() =>
            SimulatorProfileLoader.ParseJson(
                """{"id":"bad2","protocol":"Videohub","port":9990,"faults":{"fragmentWriteSize":-2}}"""));

        Assert.Throws<FormatException>(() =>
            SimulatorProfileLoader.ParseJson(
                """{"id":"bad3","protocol":"Videohub","port":9990,"faults":{"nakProbability":1.5}}"""));
    }

    [Fact]
    public async Task VideohubTcpSimulator_FragmentedTcpAndLatencyAndSignalLoss_WorkWithVideohubDriver()
    {
        var vhOptions = new VideohubProfileOptions
        {
            ModelName = "Chaos Videohub 8x8",
            VideoInputs = 8,
            VideoOutputs = 8,
            InputStatuses = new Dictionary<int, string> { [0] = "BNC" }
        };
        var faults = new FaultInjectionOptions
        {
            ResponseDelayMs = 60,
            FragmentWriteSize = 4,
            NakEveryNCommands = 2
        };

        await using var simulator = new VideohubTcpSimulator(vhOptions, port: 0, faults: faults);
        await simulator.StartListeningAsync();

        using var eventBus = new InMemoryEventBus();
        var parameters = new ConcurrentDictionary<string, Parameter>();
        using var subCts = new CancellationTokenSource();
        var subReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stream = eventBus.SubscribeAsync<ParameterChangedEvent>(subCts.Token);
        var pump = Task.Run(async () =>
        {
            subReady.SetResult();
            await foreach (var evt in stream.ConfigureAwait(false))
            {
                parameters[evt.Parameter.Id] = evt.Parameter;
            }
        });
        await subReady.Task;

        await using var transport = new TcpTransport(new TcpTransportOptions("127.0.0.1", simulator.Port)
        {
            ReadTimeout = TimeSpan.FromMilliseconds(200),
            WriteTimeout = TimeSpan.FromSeconds(2)
        });
        var device = new Device("vh-chaos", "Chaos VH", "VideoRouter", "Videohub", $"127.0.0.1:{simulator.Port}");
        await using var driver = new VideohubDriver(device, transport, eventBus, ackTimeout: TimeSpan.FromSeconds(2));
        await driver.StartAsync();

        // Initial dump must reassemble cleanly despite 4-byte TCP fragmentation.
        await WaitForConditionAsync(() =>
            parameters.TryGetValue("model_name", out var model) &&
            Equals(model.Value, "Chaos Videohub 8x8") &&
            parameters.TryGetValue("input_0_status", out var status) &&
            Equals(status.Value, "BNC"));

        // 1st TakeAsync succeeds with injected response delay.
        var sw = Stopwatch.StartNew();
        var routed = await ((IRouterControl)driver).TakeAsync(destinationIndex: 1, sourceIndex: 4);
        sw.Stop();
        Assert.Equal(4, routed.SourceIndex);
        Assert.True(sw.Elapsed >= TimeSpan.FromMilliseconds(45), $"Expected latency >= 45ms, got {sw.Elapsed.TotalMilliseconds:F1}ms.");

        // 2nd TakeAsync hits NakEveryNCommands = 2 -> InvalidOperationException without mutating route.
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await ((IRouterControl)driver).TakeAsync(destinationIndex: 1, sourceIndex: 2));
        Assert.Equal(4, simulator.GetRoutingSnapshot()[1]);

        // Toggle SDI signal loss on input 0: BNC -> None -> BNC
        var lostStatus = await simulator.ToggleInputSignalLossAsync(0);
        Assert.Equal("None", lostStatus);
        await WaitForConditionAsync(() => Equals(parameters["input_0_status"].Value, "None"));

        var restoredStatus = await simulator.ToggleInputSignalLossAsync(0);
        Assert.Equal("BNC", restoredStatus);
        await WaitForConditionAsync(() => Equals(parameters["input_0_status"].Value, "BNC"));

        await subCts.CancelAsync();
        await driver.StopAsync();
        try { await pump; } catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task Swp08TcpSimulator_FragmentedTcpAndDeterministicNak_WorkWithSwp08Driver()
    {
        var swpOptions = new Swp08ProfileOptions
        {
            InputCount = 24,
            OutputCount = 24
        };
        var faults = new FaultInjectionOptions
        {
            FragmentWriteSize = 3,
            NakEveryNCommands = 2
        };

        await using var simulator = new Swp08TcpSimulator(swpOptions, port: 0, faults: faults);
        await simulator.StartListeningAsync();

        using var eventBus = new InMemoryEventBus();
        await using var transport = new TcpTransport(new TcpTransportOptions("127.0.0.1", simulator.Port)
        {
            ReadTimeout = TimeSpan.FromMilliseconds(200),
            WriteTimeout = TimeSpan.FromSeconds(2)
        });
        var device = new Device("swp-chaos", "Chaos SW-P-08", "VideoRouter", "Swp08", $"127.0.0.1:{simulator.Port}");
        await using var driver = new Swp08Driver(device, transport, eventBus, inputCount: 24, outputCount: 24, ackTimeout: TimeSpan.FromSeconds(2));
        await driver.StartAsync();

        // 1st TakeAsync (dest 16 = 0x10 byte stuffing) succeeds under 3-byte TCP fragmentation.
        var routed = await ((IRouterControl)driver).TakeAsync(destinationIndex: 16, sourceIndex: 5);
        Assert.Equal(5, routed.SourceIndex);
        Assert.Equal(5, simulator.GetRoutingSnapshot()[(0, 0, 16)]);

        // 2nd TakeAsync hits NakEveryNCommands = 2 -> InvalidOperationException without mutating routing.
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await ((IRouterControl)driver).TakeAsync(destinationIndex: 2, sourceIndex: 4));
        Assert.Equal(2, simulator.GetRoutingSnapshot()[(0, 0, 2)]);

        await driver.StopAsync();
    }

    [Fact]
    public async Task TslUmdSimulator_FragmentedTcpDleStx_ReassemblesCleanlyInTslUmdDriver()
    {
        var tslOptions = new TslUmdProfileOptions
        {
            Version = "5.0",
            Transport = "tcp",
            DleStx = true,
            Brightness = 3
        };
        var faults = new FaultInjectionOptions
        {
            FragmentWriteSize = 3
        };

        await using var simulator = new TslUmdSimulator(tslOptions, port: 0, faults: faults);
        await simulator.StartListeningAsync();

        using var eventBus = new InMemoryEventBus();
        var events = new ConcurrentQueue<TallyChangedEvent>();
        using var subCts = new CancellationTokenSource();
        var subReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stream = eventBus.SubscribeAsync<TallyChangedEvent>(subCts.Token);
        var pump = Task.Run(async () =>
        {
            subReady.SetResult();
            await foreach (var evt in stream.ConfigureAwait(false))
            {
                events.Enqueue(evt);
            }
        });
        await subReady.Task;

        await using var transport = new TcpTransport(new TcpTransportOptions("127.0.0.1", simulator.Port)
        {
            ReadTimeout = TimeSpan.FromMilliseconds(200),
            WriteTimeout = TimeSpan.FromSeconds(2)
        });
        var device = new Device("tsl-chaos", "Chaos TSL", "TallyDisplay", "TslUmd", $"127.0.0.1:{simulator.Port}");
        await using var driver = new TslUmdDriver(device, transport, eventBus, version: TslUmdVersion.V50, useDleStx: true);
        await driver.StartAsync();

        await WaitForConditionAsync(() => simulator.ConnectedClientCount == 1);

        await simulator.SendUpdateAsync(new UmdUpdate(
            Index: 0xFE,
            Text: "CHAOS TEST",
            LeftTally: TallyState.Red,
            RightTally: TallyState.Green,
            TextTally: TallyState.Amber,
            Screen: 0xFE));

        await WaitForConditionAsync(() =>
            events.Any(e => e.Update.Screen == 0xFE && e.Update.Index == 0xFE && e.Update.Text == "CHAOS TEST"));

        await subCts.CancelAsync();
        await driver.StopAsync();
        try { await pump; } catch (OperationCanceledException) { }
    }

    private static async Task WaitForConditionAsync(Func<bool> predicate, int timeoutSeconds = 5)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(timeoutSeconds);
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (predicate())
            {
                return;
            }
            await Task.Delay(20);
        }

        throw new TimeoutException("Timed out waiting for fault injection condition.");
    }
}
