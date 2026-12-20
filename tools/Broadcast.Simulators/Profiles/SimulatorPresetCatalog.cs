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
