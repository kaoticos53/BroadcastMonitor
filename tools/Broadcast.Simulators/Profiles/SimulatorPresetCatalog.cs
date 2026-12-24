using Broadcast.Core;
using Broadcast.Protocols.HyperDeck;
using Broadcast.Protocols.Prtp;
using Broadcast.Protocols.Swp08;
using Broadcast.Protocols.TslUmd;
using Broadcast.Protocols.Videohub;

namespace Broadcast.Simulators.Profiles;

public static class SimulatorPresetCatalog
{
    private static readonly IReadOnlyDictionary<string, SimulatorProfile> Presets =
        new Dictionary<string, SimulatorProfile>(StringComparer.OrdinalIgnoreCase)
        {
            ["videohub-40x40"] = new SimulatorProfile(
                Id: "videohub-40x40",
                Name: "Blackmagic Smart Videohub 40x40",
                Protocol: SimulatorProtocol.Videohub,
                Port: VideohubConstants.DefaultPort,
                Videohub: new VideohubProfileOptions
                {
                    ModelName = "Blackmagic Smart Videohub 40x40",
                    VideoInputs = 40,
                    VideoOutputs = 40,
                    LockedOutputs = [39]
                }),

            ["videohub-mini-4x2-12g"] = new SimulatorProfile(
                Id: "videohub-mini-4x2-12g",
                Name: "Blackmagic Videohub Mini 4x2 12G",
                Protocol: SimulatorProtocol.Videohub,
                Port: VideohubConstants.DefaultPort,
                Videohub: new VideohubProfileOptions
                {
                    ModelName = "Blackmagic Videohub Mini 4x2 12G",
                    VideoInputs = 4,
                    VideoOutputs = 2
                }),

            ["videohub-mini-8x4-12g"] = new SimulatorProfile(
                Id: "videohub-mini-8x4-12g",
                Name: "Blackmagic Videohub Mini 8x4 12G",
                Protocol: SimulatorProtocol.Videohub,
                Port: VideohubConstants.DefaultPort,
                Videohub: new VideohubProfileOptions
                {
                    ModelName = "Blackmagic Videohub Mini 8x4 12G",
                    VideoInputs = 8,
                    VideoOutputs = 4
                }),

            ["videohub-10x10-12g"] = new SimulatorProfile(
                Id: "videohub-10x10-12g",
                Name: "Blackmagic Videohub 10x10 12G",
                Protocol: SimulatorProtocol.Videohub,
                Port: VideohubConstants.DefaultPort,
                Videohub: new VideohubProfileOptions
                {
                    ModelName = "Blackmagic Videohub 10x10 12G",
                    VideoInputs = 10,
                    VideoOutputs = 10,
                    SerialPorts = 1
                }),

            ["videohub-20x20-12g"] = new SimulatorProfile(
                Id: "videohub-20x20-12g",
                Name: "Blackmagic Videohub 20x20 12G",
                Protocol: SimulatorProtocol.Videohub,
                Port: VideohubConstants.DefaultPort,
                Videohub: new VideohubProfileOptions
                {
                    ModelName = "Blackmagic Videohub 20x20 12G",
                    VideoInputs = 20,
                    VideoOutputs = 20,
                    SerialPorts = 1
                }),

            ["videohub-40x40-12g"] = new SimulatorProfile(
                Id: "videohub-40x40-12g",
                Name: "Blackmagic Videohub 40x40 12G",
                Protocol: SimulatorProtocol.Videohub,
                Port: VideohubConstants.DefaultPort,
                Videohub: new VideohubProfileOptions
                {
                    ModelName = "Blackmagic Videohub 40x40 12G",
                    VideoInputs = 40,
                    VideoOutputs = 40,
                    SerialPorts = 1,
                    LockedOutputs = [39]
                }),

            ["videohub-80x80-12g"] = new SimulatorProfile(
                Id: "videohub-80x80-12g",
                Name: "Blackmagic Videohub 80x80 12G",
                Protocol: SimulatorProtocol.Videohub,
                Port: VideohubConstants.DefaultPort,
                Videohub: new VideohubProfileOptions
                {
                    ModelName = "Blackmagic Videohub 80x80 12G",
                    VideoInputs = 80,
                    VideoOutputs = 80,
                    SerialPorts = 1,
                    LockedOutputs = [79]
                }),

            ["videohub-120x120-12g"] = new SimulatorProfile(
                Id: "videohub-120x120-12g",
                Name: "Blackmagic Videohub 120x120 12G",
                Protocol: SimulatorProtocol.Videohub,
                Port: VideohubConstants.DefaultPort,
                Videohub: new VideohubProfileOptions
                {
                    ModelName = "Blackmagic Videohub 120x120 12G",
                    VideoInputs = 120,
                    VideoOutputs = 120,
                    SerialPorts = 1,
                    LockedOutputs = [119]
                }),

            ["videohub-cleanswitch-12x12"] = new SimulatorProfile(
                Id: "videohub-cleanswitch-12x12",
                Name: "Blackmagic Smart Videohub CleanSwitch 12x12",
                Protocol: SimulatorProtocol.Videohub,
                Port: VideohubConstants.DefaultPort,
                Videohub: new VideohubProfileOptions
                {
                    ModelName = "Blackmagic Smart Videohub CleanSwitch 12x12",
                    VideoInputs = 12,
                    VideoOutputs = 12,
                    SerialPorts = 1
                }),

            ["universal-videohub-72"] = new SimulatorProfile(
                Id: "universal-videohub-72",
                Name: "Blackmagic Universal Videohub 72",
                Protocol: SimulatorProtocol.Videohub,
                Port: VideohubConstants.DefaultPort,
                Videohub: new VideohubProfileOptions
                {
                    ModelName = "Blackmagic Universal Videohub 72",
                    VideoInputs = 72,
                    VideoOutputs = 72,
                    MonitoringOutputs = 2,
                    SerialPorts = 4,
                    LockedOutputs = [71],
                    InputStatuses = Enumerable.Range(0, 72)
                        .ToDictionary(i => i, i => i < 36 ? "BNC" : "Optical"),
                    OutputStatuses = Enumerable.Range(0, 72)
                        .ToDictionary(i => i, i => i < 36 ? "BNC" : "Optical"),
                    SerialPortDirections = new Dictionary<int, SerialPortDirection>
                    {
                        [0] = SerialPortDirection.Control,
                        [1] = SerialPortDirection.Slave,
                        [2] = SerialPortDirection.Auto,
                        [3] = SerialPortDirection.Auto
                    }
                }),

            ["swp08-32x32"] = new SimulatorProfile(
                Id: "swp08-32x32",
                Name: "Grass Valley / Pro-Bel Sirius 32x32",
                Protocol: SimulatorProtocol.Swp08,
                Port: Swp08Constants.DefaultPort,
                Swp08: new Swp08ProfileOptions
                {
                    InputCount = 32,
                    OutputCount = 32,
                    Matrices = [0],
                    Levels = [0, 1],
                    ProtectedDestinations = [31]
                }),

            ["tsl-v5-multiviewer"] = new SimulatorProfile(
                Id: "tsl-v5-multiviewer",
                Name: "TSL UMD v5.0 TCP Multiviewer",
                Protocol: SimulatorProtocol.TslUmd,
                Port: TslUmdConstants.DefaultPort,
                TslUmd: new TslUmdProfileOptions
                {
                    Version = "5.0",
                    Transport = "tcp",
                    DleStx = true,
                    Brightness = 3,
                    InitialDisplays =
                    [
                        new TslUmdDisplayEntry(0, 1, "CAM 1", TallyState.Red, TallyState.Off, TallyState.Red),
                        new TslUmdDisplayEntry(0, 2, "CAM 2", TallyState.Green, TallyState.Off, TallyState.Off)
                    ]
                }),

            ["hyperdeck-hd-pro"] = new SimulatorProfile(
                Id: "hyperdeck-hd-pro",
                Name: "Blackmagic HyperDeck Studio HD Pro",
                Protocol: SimulatorProtocol.HyperDeck,
                Port: HyperDeckConstants.DefaultPort,
                HyperDeck: new HyperDeckProfileOptions
                {
                    ModelName = "HyperDeck Studio HD Pro",
                    ProtocolVersion = "1.12",
                    VideoFormat = "1080p50",
                    Slot1Status = "mounted",
                    Slot1Volume = "SSD_A",
                    Slot1RemainingSeconds = 7200,
                    Slot2Status = "mounted",
                    Slot2Volume = "SSD_B",
                    Slot2RemainingSeconds = 10800
                }),

            ["nmos-st2110"] = new SimulatorProfile(
                Id: "nmos-st2110",
                Name: "AMWA NMOS ST 2110 IP Lab (8x8)",
                Protocol: SimulatorProtocol.Nmos,
                Port: 8010,
                Nmos: new NmosProfileOptions
                {
                    NodeLabel = "Studio A ST 2110 Node",
                    DeviceLabel = "Studio A IP Gateway",
                    QueryApiVersion = "v1.3",
                    ConnectionApiVersion = "v1.1",
                    SenderCount = 8,
                    ReceiverCount = 8,
                    SenderLabels = new Dictionary<int, string>
                    {
                        [0] = "CAM 1 UHD",
                        [1] = "CAM 2 UHD",
                        [2] = "CAM 3 UHD",
                        [3] = "GFX 1",
                        [4] = "PLAYOUT A",
                        [5] = "PLAYOUT B",
                        [6] = "PGM AUDIO 1",
                        [7] = "PGM AUDIO 2"
                    },
                    ReceiverLabels = new Dictionary<int, string>
                    {
                        [0] = "MV PIP 1",
                        [1] = "MV PIP 2",
                        [2] = "PGM MONITOR",
                        [3] = "PVW MONITOR",
                        [4] = "RECORDER 1",
                        [5] = "RECORDER 2",
                        [6] = "MIXER IN 1",
                        [7] = "MIXER IN 2"
                    },
                    ReceiverFormats = new Dictionary<int, string>
                    {
                        [6] = "urn:x-nmos:format:audio",
                        [7] = "urn:x-nmos:format:audio"
                    },
                    InitialRoutes = new Dictionary<int, int>
                    {
                        [0] = 0,
                        [1] = 1,
                        [2] = 4,
                        [3] = 2,
                        [6] = 6,
                        [7] = 7
                    }
                }),

            ["kroma-tp5024"] = new SimulatorProfile(
                Id: "kroma-tp5024",
                Name: "Kroma/AEQ TP5024 PRTP Intercom",
                Protocol: SimulatorProtocol.Prtp,
                Port: PrtpCodec.DefaultPort,
                Prtp: new PrtpProfileOptions
                {
                    ModelName = "Kroma/AEQ TP5024",
                    KeyCount = 24
                })
        };

    public static IReadOnlyCollection<string> PresetNames =>
        Presets.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToArray();

    public static SimulatorProfile Get(string presetName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(presetName);

        if (!Presets.TryGetValue(presetName.Trim(), out var profile))
        {
            throw new KeyNotFoundException(
                $"Unknown simulator preset '{presetName}'. Available presets: {string.Join(", ", PresetNames)}.");
        }

        return profile;
    }
}
