using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Broadcast.Protocols.Snmp;

namespace Broadcast.Infrastructure.Profiles;

public sealed class SnmpProfileLoader
{
    private static readonly Regex ProfileSlugRegex = new("^[a-zA-Z0-9_-]{1,64}$", RegexOptions.Compiled);

    private static readonly JsonSerializerOptions WriteOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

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

    public async Task<SnmpProfile> SaveProfileAsync(
        string profilesDirectory,
        SnmpProfile profile,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(profilesDirectory);
        ArgumentNullException.ThrowIfNull(profile);

        if (string.IsNullOrWhiteSpace(profile.ProfileId) || !ProfileSlugRegex.IsMatch(profile.ProfileId))
        {
            throw new InvalidDataException("ProfileId must match ^[a-zA-Z0-9_-]{1,64}$.");
        }

        if (string.IsNullOrWhiteSpace(profile.Name))
        {
            throw new InvalidDataException("Profile Name is required.");
        }

        Directory.CreateDirectory(profilesDirectory);
        var root = Path.GetFullPath(profilesDirectory);
        if (!root.EndsWith(Path.DirectorySeparatorChar))
        {
            root += Path.DirectorySeparatorChar;
        }

        var targetPath = Path.GetFullPath(Path.Combine(root, $"{profile.ProfileId}.json"));
        if (!targetPath.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Invalid profile path.");
        }

        var tempPath = $"{targetPath}.{Guid.NewGuid():N}.tmp";
        await using (var stream = File.Create(tempPath))
        {
            await JsonSerializer.SerializeAsync(stream, profile, WriteOptions, cancellationToken)
                .ConfigureAwait(false);
        }

        // Validate round-trip with SnmpProfileParser before moving
        var writtenJson = await File.ReadAllTextAsync(tempPath, cancellationToken).ConfigureAwait(false);
        SnmpProfileParser.Parse(writtenJson);

        File.Move(tempPath, targetPath, overwrite: true);
        return profile;
    }
}
