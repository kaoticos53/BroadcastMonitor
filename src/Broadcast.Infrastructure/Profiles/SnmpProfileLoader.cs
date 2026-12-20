using Broadcast.Protocols.Snmp;

namespace Broadcast.Infrastructure.Profiles;

public sealed class SnmpProfileLoader
{
    public SnmpProfile LoadFromFile(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        var json = File.ReadAllText(filePath);
        return SnmpProfileParser.Parse(json);
    }

    public IReadOnlyDictionary<string, SnmpProfile> LoadDirectory(string directoryPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);

        if (!Directory.Exists(directoryPath))
        {
            throw new DirectoryNotFoundException($"SNMP profiles directory not found: '{directoryPath}'.");
        }

        var profiles = new Dictionary<string, SnmpProfile>(StringComparer.OrdinalIgnoreCase);

        foreach (var file in Directory.EnumerateFiles(directoryPath, "*.json", SearchOption.TopDirectoryOnly)
                     .OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
        {
            var profile = LoadFromFile(file);
            if (!profiles.TryAdd(profile.ProfileId, profile))
            {
                throw new InvalidOperationException(
                    $"Duplicate SNMP profile id '{profile.ProfileId}' found in '{file}'.");
            }
        }

        return profiles;
    }
}
