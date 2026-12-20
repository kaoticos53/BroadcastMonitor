using Broadcast.Core;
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
