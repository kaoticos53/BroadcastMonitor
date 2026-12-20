using System.Text.Json;
using System.Text.Json.Serialization;

namespace Broadcast.Simulators.Profiles;

public static class SimulatorScenarioLoader
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public static SimulatorScenario LoadFromFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"Simulator scenario not found: '{path}'.", path);
        }

        var fullPath = Path.GetFullPath(path);
        var baseDir = Path.GetDirectoryName(fullPath) ?? Directory.GetCurrentDirectory();
        var json = File.ReadAllText(fullPath);
        return ParseJson(json, baseDir);
    }

    public static SimulatorScenario ParseJson(string json, string baseDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        ArgumentException.ThrowIfNullOrWhiteSpace(baseDirectory);

        SimulatorScenarioDocument? doc;
        try
        {
            doc = JsonSerializer.Deserialize<SimulatorScenarioDocument>(json, JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new FormatException($"Invalid simulator scenario JSON: {ex.Message}", ex);
        }

        if (doc is null || string.IsNullOrWhiteSpace(doc.Id))
        {
            throw new FormatException("Simulator scenario must define a non-empty 'id'.");
        }

        if (doc.Devices is null || doc.Devices.Count == 0)
        {
            throw new FormatException("Simulator scenario must define at least one device.");
        }

        var normalizedBaseDir = Path.GetFullPath(baseDirectory);
        if (!normalizedBaseDir.EndsWith(Path.DirectorySeparatorChar))
        {
            normalizedBaseDir += Path.DirectorySeparatorChar;
        }

        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenPorts = new HashSet<int>();
        var resolved = new List<ResolvedScenarioDevice>(doc.Devices.Count);

        foreach (var entry in doc.Devices)
        {
            if (string.IsNullOrWhiteSpace(entry.Id))
            {
                throw new FormatException("Every scenario device entry must have a non-empty 'id'.");
            }

            if (!seenIds.Add(entry.Id.Trim()))
            {
                throw new FormatException($"Duplicate scenario device id '{entry.Id}'.");
            }

            SimulatorProfile profile;
            if (!string.IsNullOrWhiteSpace(entry.Preset))
            {
                profile = SimulatorPresetCatalog.Get(entry.Preset);
            }
            else if (!string.IsNullOrWhiteSpace(entry.ProfilePath))
            {
                if (Path.IsPathRooted(entry.ProfilePath))
                {
                    throw new FormatException($"Scenario device '{entry.Id}' profilePath must be relative.");
                }

                var candidate = Path.GetFullPath(Path.Combine(normalizedBaseDir, entry.ProfilePath));
                if (!candidate.StartsWith(normalizedBaseDir, StringComparison.OrdinalIgnoreCase))
                {
                    throw new FormatException($"Scenario device '{entry.Id}' profilePath '{entry.ProfilePath}' escapes scenario directory.");
                }

                profile = SimulatorProfileLoader.LoadFromFile(candidate);
            }
            else
            {
                throw new FormatException($"Scenario device '{entry.Id}' must specify either 'preset' or 'profilePath'.");
            }

            var port = entry.Port ?? profile.Port;
            if (port is < 0 or > 65535)
            {
                throw new FormatException($"Scenario device '{entry.Id}' port {port} must be between 0 and 65535.");
            }

            if (port > 0 && !seenPorts.Add(port))
            {
                throw new FormatException($"Duplicate non-zero port {port} in scenario '{doc.Id}'.");
            }

            resolved.Add(new ResolvedScenarioDevice(entry.Id.Trim(), profile, port));
        }

        return new SimulatorScenario(
            Id: doc.Id.Trim(),
            Name: string.IsNullOrWhiteSpace(doc.Name) ? doc.Id.Trim() : doc.Name.Trim(),
            Devices: resolved);
    }
}
