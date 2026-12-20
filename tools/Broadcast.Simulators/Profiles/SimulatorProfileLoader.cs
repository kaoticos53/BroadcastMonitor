using System.Text.Json;
using System.Text.Json.Serialization;
using Broadcast.Protocols.TslUmd;

namespace Broadcast.Simulators.Profiles;

public static class SimulatorProfileLoader
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public static SimulatorProfile LoadFromFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"Simulator profile not found: '{path}'.", path);
        }

        var json = File.ReadAllText(path);
        return ParseJson(json);
    }

    public static SimulatorProfile ParseJson(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);

        SimulatorProfile? profile;
        try
        {
            profile = JsonSerializer.Deserialize<SimulatorProfile>(json, JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new FormatException($"Invalid simulator profile JSON: {ex.Message}", ex);
        }

        if (profile is null || string.IsNullOrWhiteSpace(profile.Id))
        {
            throw new FormatException("Simulator profile must define a non-empty 'id'.");
        }

        if (profile.Port is < 0 or > 65535)
        {
            throw new FormatException($"Simulator profile port {profile.Port} must be between 0 and 65535.");
        }

        ValidateProtocolOptions(profile);
        ValidateFaultOptions(profile.Faults);
        return profile;
    }

    private static void ValidateFaultOptions(FaultInjectionOptions? faults)
    {
        if (faults is null)
        {
            return;
        }

        if (faults.ResponseDelayMs < 0)
        {
            throw new FormatException("Fault option 'responseDelayMs' cannot be negative.");
        }

        if (faults.JitterMs < 0)
        {
            throw new FormatException("Fault option 'jitterMs' cannot be negative.");
        }

        if (faults.FragmentWriteSize < 0)
        {
            throw new FormatException("Fault option 'fragmentWriteSize' cannot be negative.");
        }

        if (faults.FragmentDelayMs < 0)
        {
            throw new FormatException("Fault option 'fragmentDelayMs' cannot be negative.");
        }

        if (faults.NakEveryNCommands < 0)
        {
            throw new FormatException("Fault option 'nakEveryNCommands' cannot be negative.");
        }

        if (!double.IsFinite(faults.NakProbability) || faults.NakProbability is < 0.0 or > 1.0)
        {
            throw new FormatException("Fault option 'nakProbability' must be between 0.0 and 1.0.");
        }
    }

    private static void ValidateProtocolOptions(SimulatorProfile profile)
    {
        switch (profile.Protocol)
        {
            case SimulatorProtocol.Videohub:
            {
                var opts = profile.Videohub ?? new VideohubProfileOptions();
                if (opts.VideoInputs <= 0 || opts.VideoOutputs <= 0)
                {
                    throw new FormatException("Videohub profile 'videoInputs' and 'videoOutputs' must be greater than zero.");
                }
                if (opts.MonitoringOutputs < 0 || opts.SerialPorts < 0)
                {
                    throw new FormatException("Videohub profile 'monitoringOutputs' and 'serialPorts' cannot be negative.");
                }
                break;
            }

            case SimulatorProtocol.Swp08:
            {
                var opts = profile.Swp08 ?? new Swp08ProfileOptions();
                if (opts.InputCount <= 0 || opts.OutputCount <= 0)
                {
                    throw new FormatException("Swp08 profile 'inputCount' and 'outputCount' must be greater than zero.");
                }
                break;
            }

            case SimulatorProtocol.TslUmd:
            {
                var opts = profile.TslUmd ?? new TslUmdProfileOptions();
                var version = opts.Version?.Trim();
                if (!string.Equals(version, "3.1", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(version, "5.0", StringComparison.OrdinalIgnoreCase))
                {
                    throw new FormatException($"Unsupported TSL UMD version '{opts.Version}'. Expected '3.1' or '5.0'.");
                }
                var transport = opts.Transport?.Trim();
                if (!string.Equals(transport, "udp", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(transport, "tcp", StringComparison.OrdinalIgnoreCase))
                {
                    throw new FormatException($"Unsupported TSL UMD transport '{opts.Transport}'. Expected 'udp' or 'tcp'.");
                }
                if (opts.Brightness > TslUmdConstants.MaxBrightness)
                {
                    throw new FormatException($"TSL UMD brightness {opts.Brightness} must be between 0 and {TslUmdConstants.MaxBrightness}.");
                }
                if (opts.AutoCycleMs < 0)
                {
                    throw new FormatException("TSL UMD 'autoCycleMs' cannot be negative.");
                }
                break;
            }

            case SimulatorProtocol.Nmos:
            {
                var opts = profile.Nmos ?? new NmosProfileOptions();
                if (opts.SenderCount <= 0 || opts.ReceiverCount <= 0)
                {
                    throw new FormatException("NMOS profile 'senderCount' and 'receiverCount' must be greater than zero.");
                }
                break;
            }

            default:
                throw new FormatException($"Unsupported simulator protocol '{profile.Protocol}'.");
        }
    }
}
