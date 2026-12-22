using System.Collections.Concurrent;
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

public sealed class SimulatorProfilesTests
{
    private static string SimulatorsDir => Path.Combine(AppContext.BaseDirectory, "simulators");

    [Fact]
    public void SimulatorProfileLoader_LoadsAndValidates_VideohubSwp08AndTslProfiles()
    {
        var vh = SimulatorProfileLoader.LoadFromFile(Path.Combine(SimulatorsDir, "bmd-videohub-40x40.json"));
        Assert.Equal("bmd-videohub-40x40", vh.Id);
        Assert.Equal(SimulatorProtocol.Videohub, vh.Protocol);
        Assert.NotNull(vh.Videohub);
        Assert.Equal("Blackmagic Smart Videohub 40x40", vh.Videohub!.ModelName);
        Assert.Equal(40, vh.Videohub.VideoInputs);
        Assert.Equal(40, vh.Videohub.VideoOutputs);
        Assert.Contains(39, vh.Videohub.LockedOutputs!);

        var swp = SimulatorProfileLoader.LoadFromFile(Path.Combine(SimulatorsDir, "probel-sirius-32x32.json"));
        Assert.Equal(SimulatorProtocol.Swp08, swp.Protocol);
        Assert.NotNull(swp.Swp08);
        Assert.Equal(32, swp.Swp08!.InputCount);
        Assert.Equal([0, 1], swp.Swp08.Levels);
        Assert.Contains(31, swp.Swp08.ProtectedDestinations!);

        var tsl = SimulatorProfileLoader.LoadFromFile(Path.Combine(SimulatorsDir, "tsl-multiviewer-v5.json"));
        Assert.Equal(SimulatorProtocol.TslUmd, tsl.Protocol);
        Assert.NotNull(tsl.TslUmd);
        Assert.Equal("5.0", tsl.TslUmd!.Version);
        Assert.True(tsl.TslUmd.DleStx);
        Assert.Equal(2, tsl.TslUmd.InitialDisplays!.Count);

        Assert.Throws<FormatException>(() =>
            SimulatorProfileLoader.ParseJson("{\"id\":\"bad\",\"protocol\":\"Unknown\",\"port\":1234}"));

        Assert.Throws<FormatException>(() =>
            SimulatorProfileLoader.ParseJson("{\"id\":\"bad-vh\",\"protocol\":\"Videohub\",\"port\":9990,\"videohub\":{\"videoInputs\":0,\"videoOutputs\":8}}"));
    }

    [Fact]
    public async Task VideohubTcpSimulator_With40x40Profile_SendsModelNameLabelsLocksAndStatuses()
    {
        var profile = SimulatorProfileLoader.LoadFromFile(Path.Combine(SimulatorsDir, "bmd-videohub-40x40.json"));
        await using var simulator = new VideohubTcpSimulator(profile.Videohub!, port: 0);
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
            ReadTimeout = TimeSpan.FromMilliseconds(150),
            WriteTimeout = TimeSpan.FromSeconds(2)
        });
        var device = new Device("vh-40", "Smart Videohub 40x40", "VideoRouter", "Videohub", $"127.0.0.1:{simulator.Port}");
        await using var driver = new VideohubDriver(device, transport, eventBus);
        await driver.StartAsync();

        await WaitForConditionAsync(() =>
            parameters.ContainsKey("model_name") &&
            parameters.ContainsKey("video_inputs") &&
            parameters.ContainsKey("input_3_status"));

        Assert.Equal("Blackmagic Smart Videohub 40x40", parameters["model_name"].Value);
        Assert.Equal(40, parameters["video_inputs"].Value);
        Assert.Equal(40, parameters["video_outputs"].Value);
        Assert.Equal("None", parameters["input_3_status"].Value);

        var ports = await driver.GetPortsAsync();
        Assert.Equal(80, ports.Count);
        Assert.Contains(ports, p => p.Direction == RouterPortDirection.Input && p.Index == 2 && p.Label == "EVS 1");
        Assert.Contains(ports, p => p.Direction == RouterPortDirection.Output && p.Index == 39 && p.Label == "MON WALL 40" && p.IsLocked);

        // Output 39 is locked in profile -> InvalidOperationException
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await ((IRouterControl)driver).TakeAsync(destinationIndex: 39, sourceIndex: 1));

        await subCts.CancelAsync();
        await driver.StopAsync();
        try { await pump; } catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task Swp08TcpSimulator_WithMultiLevelProfile_RoutesLevelsAndRejectsProtectedWithNak()
    {
        var profile = SimulatorProfileLoader.LoadFromFile(Path.Combine(SimulatorsDir, "probel-sirius-32x32.json"));
        await using var simulator = new Swp08TcpSimulator(profile.Swp08!, port: 0);
        await simulator.StartListeningAsync();

        using var eventBus = new InMemoryEventBus();
        await using var transport = new TcpTransport(new TcpTransportOptions("127.0.0.1", simulator.Port)
        {
            ReadTimeout = TimeSpan.FromMilliseconds(150),
            WriteTimeout = TimeSpan.FromSeconds(2)
        });
        var device = new Device("swp-32", "Sirius 32x32", "VideoRouter", "Swp08", $"127.0.0.1:{simulator.Port}");
        await using var driver = new Swp08Driver(device, transport, eventBus, inputCount: 32, outputCount: 32);
        await driver.StartAsync();

        var routedLvl0 = await ((IRouterControl)driver).TakeAsync(destinationIndex: 10, sourceIndex: 4, level: "Level 0");
        Assert.Equal(4, routedLvl0.SourceIndex);

        var routedLvl1 = await ((IRouterControl)driver).TakeAsync(destinationIndex: 10, sourceIndex: 7, level: "Level 1");
        Assert.Equal(7, routedLvl1.SourceIndex);
        Assert.Equal(7, simulator.GetRoutingSnapshot()[(0, 1, 10)]);

        // Destination 31 is protected in profile -> simulator responds NAK -> driver throws InvalidOperationException
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await ((IRouterControl)driver).TakeAsync(destinationIndex: 31, sourceIndex: 2, level: "Level 0"));

        await driver.StopAsync();
    }

    [Fact]
    public async Task TslUmdSimulator_WithProfileAndAutoCycle_SendsInitialAndCycledUpdates()
    {
        var options = new TslUmdProfileOptions
        {
            Version = "5.0",
            Transport = "tcp",
            DleStx = true,
            Brightness = 3,
            AutoCycleMs = 40,
            InitialDisplays =
            [
                new TslUmdDisplayEntry(0, 1, "CAM 1", TallyState.Red, TallyState.Off, TallyState.Red),
                new TslUmdDisplayEntry(0, 2, "CAM 2", TallyState.Green, TallyState.Off, TallyState.Off)
            ]
        };

        await using var simulator = new TslUmdSimulator(options, port: 0);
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
            ReadTimeout = TimeSpan.FromMilliseconds(150),
            WriteTimeout = TimeSpan.FromSeconds(2)
        });
        var device = new Device("tsl-mv-prof", "TSL MV", "TallyDisplay", "TslUmd", $"127.0.0.1:{simulator.Port}");
        await using var driver = new TslUmdDriver(device, transport, eventBus, version: TslUmdVersion.V50, useDleStx: true);
        await driver.StartAsync();

        // Expect initial displays + auto-cycle updates
        await WaitForConditionAsync(() =>
            events.Any(e => e.Update.Index == 1 && e.Update.Text == "CAM 1") &&
            events.Count >= 4);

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

        throw new TimeoutException("Timed out waiting for simulator profile condition.");
    }

    [Fact]
    public void SimulatorPresetCatalog_ExposesAllOfficialVideohubSeriesPresets()
    {
        // Existing legacy preset stays available.
        var legacy = SimulatorPresetCatalog.Get("videohub-40x40");
        Assert.Equal(40, legacy.Videohub!.VideoInputs);

        var expected = new[]
        {
            (Name: "videohub-mini-4x2-12g", In: 4, Out: 2, Mon: 0, Ser: 0),
            (Name: "videohub-mini-8x4-12g", In: 8, Out: 4, Mon: 0, Ser: 0),
            (Name: "videohub-10x10-12g", In: 10, Out: 10, Mon: 0, Ser: 1),
            (Name: "videohub-20x20-12g", In: 20, Out: 20, Mon: 0, Ser: 1),
            (Name: "videohub-40x40-12g", In: 40, Out: 40, Mon: 0, Ser: 1),
            (Name: "videohub-80x80-12g", In: 80, Out: 80, Mon: 0, Ser: 1),
            (Name: "videohub-120x120-12g", In: 120, Out: 120, Mon: 0, Ser: 1),
            (Name: "videohub-cleanswitch-12x12", In: 12, Out: 12, Mon: 0, Ser: 1),
            (Name: "universal-videohub-72", In: 72, Out: 72, Mon: 2, Ser: 4)
        };

        foreach (var item in expected)
        {
            var preset = SimulatorPresetCatalog.Get(item.Name);
            Assert.Equal(SimulatorProtocol.Videohub, preset.Protocol);
            Assert.Equal(9990, preset.Port);
            Assert.NotNull(preset.Videohub);
            Assert.Equal(item.In, preset.Videohub!.VideoInputs);
            Assert.Equal(item.Out, preset.Videohub.VideoOutputs);
            Assert.Equal(item.Mon, preset.Videohub.MonitoringOutputs);
            Assert.Equal(item.Ser, preset.Videohub.SerialPorts);
        }

        var univ = SimulatorPresetCatalog.Get("universal-videohub-72").Videohub!;
        Assert.NotNull(univ.InputStatuses);
        Assert.NotNull(univ.OutputStatuses);
        Assert.Equal("BNC", univ.InputStatuses![0]);
        Assert.Equal("BNC", univ.InputStatuses[35]);
        Assert.Equal("Optical", univ.InputStatuses[36]);
        Assert.Equal("Optical", univ.InputStatuses[71]);
        Assert.Equal("BNC", univ.OutputStatuses![0]);
        Assert.Equal("Optical", univ.OutputStatuses[36]);
        Assert.NotNull(univ.SerialPortDirections);
        Assert.Equal(SerialPortDirection.Control, univ.SerialPortDirections![0]);
        Assert.Equal(SerialPortDirection.Slave, univ.SerialPortDirections[1]);
        Assert.Equal(SerialPortDirection.Auto, univ.SerialPortDirections[2]);
        Assert.Equal(SerialPortDirection.Auto, univ.SerialPortDirections[3]);
    }
}
