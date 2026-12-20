using System.Net;
using System.Net.Sockets;
using Broadcast.Contracts;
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

public sealed class SimulatorScenariosTests
{
    private static string SimulatorsDir => Path.Combine(AppContext.BaseDirectory, "simulators");

    [Fact]
    public void SimulatorPresetCatalog_ResolvesBuiltInPresets()
    {
        Assert.Contains("videohub-40x40", SimulatorPresetCatalog.PresetNames);
        Assert.Contains("swp08-32x32", SimulatorPresetCatalog.PresetNames);
        Assert.Contains("tsl-v5-multiviewer", SimulatorPresetCatalog.PresetNames);
        Assert.Contains("nmos-st2110", SimulatorPresetCatalog.PresetNames);

        var vh = SimulatorPresetCatalog.Get("videohub-40x40");
        Assert.Equal(SimulatorProtocol.Videohub, vh.Protocol);
        Assert.Equal(40, vh.Videohub!.VideoInputs);
        Assert.Equal(40, vh.Videohub.VideoOutputs);

        var swp = SimulatorPresetCatalog.Get("swp08-32x32");
        Assert.Equal(SimulatorProtocol.Swp08, swp.Protocol);
        Assert.Equal(32, swp.Swp08!.InputCount);

        var tsl = SimulatorPresetCatalog.Get("tsl-v5-multiviewer");
        Assert.Equal(SimulatorProtocol.TslUmd, tsl.Protocol);
        Assert.True(tsl.TslUmd!.DleStx);

        var nmos = SimulatorPresetCatalog.Get("nmos-st2110");
        Assert.Equal(SimulatorProtocol.Nmos, nmos.Protocol);
        Assert.Equal(8, nmos.Nmos!.SenderCount);
        Assert.Equal(8, nmos.Nmos.ReceiverCount);

        Assert.Throws<KeyNotFoundException>(() => SimulatorPresetCatalog.Get("non-existent-preset"));
    }

    [Fact]
    public void SimulatorScenarioLoader_LoadsAndValidates_MultiDeviceScenario()
    {
        var scenario = SimulatorScenarioLoader.LoadFromFile(Path.Combine(SimulatorsDir, "studio-a.json"));
        Assert.Equal("studio-a", scenario.Id);
        Assert.Equal(4, scenario.Devices.Count);
        Assert.Equal("vh-40x40", scenario.Devices[0].Id);
        Assert.Equal(SimulatorProtocol.Videohub, scenario.Devices[0].Profile.Protocol);
        Assert.Equal("swp-32x32", scenario.Devices[1].Id);
        Assert.Equal(SimulatorProtocol.Swp08, scenario.Devices[1].Profile.Protocol);
        Assert.Equal("tsl-mv-v5", scenario.Devices[2].Id);
        Assert.Equal(SimulatorProtocol.TslUmd, scenario.Devices[2].Profile.Protocol);
        Assert.Equal("nmos-ip", scenario.Devices[3].Id);
        Assert.Equal(SimulatorProtocol.Nmos, scenario.Devices[3].Profile.Protocol);

        // Duplicate non-zero port rejected
        Assert.Throws<FormatException>(() =>
            SimulatorScenarioLoader.ParseJson(
                """
                {
                  "id": "dup",
                  "name": "Duplicate ports",
                  "devices": [
                    { "id": "d1", "preset": "videohub-40x40", "port": 9990 },
                    { "id": "d2", "preset": "swp08-32x32", "port": 9990 }
                  ]
                }
                """,
                SimulatorsDir));
    }

    [Fact]
    public async Task SimulatorHostManager_RunsMultiDeviceScenario_AndDriversConnectSimultaneously()
    {
        var scenario = SimulatorScenarioLoader.ParseJson(
            """
            {
              "id": "test-lab",
              "name": "Ephemeral Lab",
              "devices": [
                { "id": "vh-lab", "preset": "videohub-40x40", "port": 0 },
                { "id": "swp-lab", "preset": "swp08-32x32", "port": 0 },
                { "id": "tsl-lab", "preset": "tsl-v5-multiviewer", "port": 0 }
              ]
            }
            """,
            SimulatorsDir);

        await using var manager = SimulatorHostManager.FromScenario(scenario);
        await manager.StartAllAsync();

        Assert.Equal(3, manager.Instances.Count);
        Assert.All(manager.Instances, inst =>
        {
            Assert.True(inst.IsListening);
            Assert.True(inst.Port > 0);
        });

        var vhInst = manager.Instances.Single(i => i.Id == "vh-lab");
        var swpInst = manager.Instances.Single(i => i.Id == "swp-lab");
        var tslInst = manager.Instances.Single(i => i.Id == "tsl-lab");

        using var eventBus = new InMemoryEventBus();

        await using var vhTransport = new TcpTransport(new TcpTransportOptions("127.0.0.1", vhInst.Port) { ReadTimeout = TimeSpan.FromMilliseconds(150) });
        await using var vhDriver = new VideohubDriver(new Device("vh-lab", "VH", "VideoRouter", "Videohub", $"127.0.0.1:{vhInst.Port}"), vhTransport, eventBus);

        await using var swpTransport = new TcpTransport(new TcpTransportOptions("127.0.0.1", swpInst.Port) { ReadTimeout = TimeSpan.FromMilliseconds(150) });
        await using var swpDriver = new Swp08Driver(new Device("swp-lab", "SWP", "VideoRouter", "Swp08", $"127.0.0.1:{swpInst.Port}"), swpTransport, eventBus, inputCount: 32, outputCount: 32);

        await using var tslTransport = new TcpTransport(new TcpTransportOptions("127.0.0.1", tslInst.Port) { ReadTimeout = TimeSpan.FromMilliseconds(150) });
        await using var tslDriver = new TslUmdDriver(new Device("tsl-lab", "TSL", "TallyDisplay", "TslUmd", $"127.0.0.1:{tslInst.Port}"), tslTransport, eventBus, version: TslUmdVersion.V50, useDleStx: true);

        await Task.WhenAll(vhDriver.StartAsync(), swpDriver.StartAsync(), tslDriver.StartAsync());

        var vhRoute = await ((IRouterControl)vhDriver).TakeAsync(destinationIndex: 2, sourceIndex: 10);
        Assert.Equal(10, vhRoute.SourceIndex);

        var swpRoute = await ((IRouterControl)swpDriver).TakeAsync(destinationIndex: 3, sourceIndex: 9);
        Assert.Equal(9, swpRoute.SourceIndex);

        await tslDriver.SendUmdAsync(new UmdUpdate(5, "LAB OK", TallyState.Green, TallyState.Off, TallyState.Off));
        var tslDisplays = await tslDriver.GetDisplaysAsync();
        Assert.Contains(tslDisplays, d => d.Index == 5 && d.Text == "LAB OK");

        await manager.DropAllAsync();
        Assert.All(manager.Instances, inst => Assert.False(inst.IsListening));

        await manager.StartAllAsync();
        Assert.All(manager.Instances, inst => Assert.True(inst.IsListening));

        await Task.WhenAll(vhDriver.StopAsync(), swpDriver.StopAsync(), tslDriver.StopAsync());
    }

    [Fact]
    public async Task SimulatorHostManager_SupportsAnyBindAddress_ForContainerNetworking()
    {
        var scenario = SimulatorScenarioLoader.ParseJson(
            """
            {
              "id": "docker-lab",
              "name": "Docker Bind Lab",
              "devices": [
                { "id": "vh-any", "preset": "videohub-40x40", "port": 0 },
                { "id": "swp-any", "preset": "swp08-32x32", "port": 0 },
                { "id": "tsl-any", "preset": "tsl-v5-multiviewer", "port": 0 },
                { "id": "nmos-any", "preset": "nmos-st2110", "port": 0 }
              ]
            }
            """,
            SimulatorsDir);

        await using var manager = SimulatorHostManager.FromScenario(scenario, IPAddress.Any);
        await manager.StartAllAsync();

        foreach (var inst in manager.Instances)
        {
            Assert.True(inst.IsListening);
            Assert.True(inst.Port > 0);

            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, inst.Port);
            Assert.True(client.Connected);
        }
    }
}
