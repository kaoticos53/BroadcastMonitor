using Broadcast.Core;

namespace Broadcast.Tests;

public sealed class PortTechnicalSnapshotBuilderTests
{
    [Fact]
    public void Build_InheritsUpstreamSnmpMetricsWhenRouterHasNoLocalSignalSensors()
    {
        var now = DateTimeOffset.UtcNow;
        var layout = new TopologyLayout(
            Nodes:
            [
                new TopologyNodePosition("probe-1", 0, 0, TopologyNodeKind.Device, "SDI Probe"),
                new TopologyNodePosition("vh-1", 200, 0, TopologyNodeKind.Device, "Videohub")
            ],
            Edges:
            [
                new TopologyEdge("e1", "probe-1", "vh-1", "SDI", SignalType.Sdi, SourcePortIndex: 0, TargetPortIndex: 0, Level: "Video")
            ],
            UpdatedAt: now,
            Id: "default");

        var deviceStates = new Dictionary<string, SignalDeviceState>
        {
            ["probe-1"] = new("probe-1", ConnectionState.Connected, [], []),
            ["vh-1"] = new("vh-1", ConnectionState.Connected, [], [
                new Crosspoint("vh-1", DestinationIndex: 2, SourceIndex: 0, Level: "Video", IsLocked: false, UpdatedAt: now)
            ])
        };

        var parameters = new Dictionary<string, IReadOnlyList<Parameter>>
        {
            ["probe-1"] =
            [
                new Parameter("probe-1", "optical_rx_power.1", "Optical RX Power [1]", -4.2, now, "dBm", true, PortIndex: 0, PortDirection: RouterPortDirection.Output, Category: "Optical"),
                new Parameter("probe-1", "sdi_crc_errors.1", "SDI CRC Errors [1]", 0, now, null, true, PortIndex: 0, PortDirection: RouterPortDirection.Output, Category: "Signal")
            ],
            ["vh-1"] =
            [
                new Parameter("vh-1", "take_mode", "Take Mode", false, now, null, true, Category: "Hardware")
            ]
        };

        var routerConfigs = new Dictionary<string, RouterConfigurationSnapshot>
        {
            ["vh-1"] = new(
                DeviceId: "vh-1",
                ModelName: "Videohub 40x40 12G",
                FriendlyName: "Videohub",
                ProtocolVersion: "2.8",
                TakeMode: false,
                OutputTakeModes: new Dictionary<int, bool>(),
                VideoInputStatuses: new Dictionary<int, PortHardwareStatus> { [0] = PortHardwareStatus.Bnc },
                VideoOutputStatuses: new Dictionary<int, PortHardwareStatus> { [2] = PortHardwareStatus.Optical },
                SerialPortDirections: new Dictionary<int, SerialPortDirection> { [0] = SerialPortDirection.Control },
                VideoOutputLocks: new Dictionary<int, RouterLockOwnership>(),
                MonitoringOutputLocks: new Dictionary<int, RouterLockOwnership>(),
                SerialPortLocks: new Dictionary<int, RouterLockOwnership>(),
                InitialDumpCompleted: true,
                UpdatedAt: now)
        };

        var snapshot = PortTechnicalSnapshotBuilder.Build(
            layout,
            deviceStates,
            new Dictionary<(string, int), SignalEssence>(),
            [new PortLabelConfig("probe-1", RouterPortDirection.Output, "Video", 0, "CAM UHD 1", PortLabelMode.Fixed, now)],
            new Dictionary<string, IReadOnlyList<RouterPort>>(),
            parameters,
            blueprintsByDevice: null,
            routerConfigs,
            nodeId: "vh-1",
            portIndex: 2,
            direction: RouterPortDirection.Output,
            level: "Video");

        Assert.Equal("CAM UHD 1", snapshot.Label?.TracedSourceLabel);
        Assert.Equal(PortHardwareStatus.Optical, snapshot.HardwareStatus);
        Assert.Equal(PortMediaType.OpticalSdi, snapshot.MediaType);
        Assert.Equal(2, snapshot.Metrics.Count);
        Assert.All(snapshot.Metrics, m =>
        {
            Assert.True(m.IsInheritedFromUpstream);
            Assert.Equal("probe-1", m.SourceDeviceId);
        });
        Assert.Contains(snapshot.Metrics, m => m.Id == "optical_rx_power.1" && m.ValueText == "-4.2" && m.Unit == "dBm");

        // Serial level must always report Rs422 with null HardwareStatus (never BNC).
        var serialSnapshot = PortTechnicalSnapshotBuilder.Build(
            layout,
            deviceStates,
            new Dictionary<(string, int), SignalEssence>(),
            [],
            new Dictionary<string, IReadOnlyList<RouterPort>>(),
            parameters,
            blueprintsByDevice: null,
            routerConfigs,
            nodeId: "vh-1",
            portIndex: 0,
            direction: RouterPortDirection.Output,
            level: "Serial");

        Assert.Equal(PortMediaType.Rs422, serialSnapshot.MediaType);
        Assert.Null(serialSnapshot.HardwareStatus);
        Assert.Equal(SerialPortDirection.Control, serialSnapshot.SerialDirection);
    }

    [Fact]
    public void Build_PrefersLocalPortMetricsAndPropagatesAlarmsOnImpact()
    {
        var now = DateTimeOffset.UtcNow;
        var layout = new TopologyLayout(
            Nodes:
            [
                new TopologyNodePosition("src-1", 0, 0, TopologyNodeKind.Device, "Source"),
                new TopologyNodePosition("dst-1", 200, 0, TopologyNodeKind.Device, "Dest")
            ],
            Edges:
            [
                new TopologyEdge("e1", "src-1", "dst-1", "SDI", SignalType.Sdi, SourcePortIndex: 0, TargetPortIndex: 0, Level: "Video")
            ],
            UpdatedAt: now,
            Id: "default");

        var alarm = Alarm.Raise("src-1:los", "src-1", "SIGNAL_LOS", AlarmSeverity.Critical, "Loss of signal", now);
        var deviceStates = new Dictionary<string, SignalDeviceState>
        {
            ["src-1"] = new("src-1", ConnectionState.Connected, [alarm], []),
            ["dst-1"] = new("dst-1", ConnectionState.Connected, [], [])
        };

        var essences = new Dictionary<(string, int), SignalEssence>
        {
            [("src-1", 0)] = new("src-1", 0, "CAM 1", "1080p50", "3G-SDI", SignalPresence.LossOfSignal, 8, null, false, TallyState.Off, now)
        };

        var parameters = new Dictionary<string, IReadOnlyList<Parameter>>
        {
            ["src-1"] = [new Parameter("src-1", "sdi_bitrate_mbps.1", "Upstream Bitrate", 2970, now, "Mbps", true, PortIndex: 0, PortDirection: RouterPortDirection.Output, Category: "Signal")],
            ["dst-1"] = [new Parameter("dst-1", "local_crc", "Local CRC", 5, now, null, true, PortIndex: 0, PortDirection: RouterPortDirection.Input, Category: "Signal")]
        };

        var snapshot = PortTechnicalSnapshotBuilder.Build(
            layout,
            deviceStates,
            essences,
            [],
            new Dictionary<string, IReadOnlyList<RouterPort>>(),
            parameters,
            blueprintsByDevice: null,
            routerConfigsByDevice: null,
            nodeId: "dst-1",
            portIndex: 0,
            direction: RouterPortDirection.Input,
            level: "Video");

        Assert.True(snapshot.IsImpacted);
        Assert.Equal(SignalPresence.LossOfSignal, snapshot.Essence?.Presence);
        Assert.Single(snapshot.Metrics);
        Assert.False(snapshot.Metrics[0].IsInheritedFromUpstream);
        Assert.Equal("local_crc", snapshot.Metrics[0].Id);
        Assert.Contains(snapshot.ActiveAlarms, a => a.Code == "SIGNAL_LOS");
    }
}
