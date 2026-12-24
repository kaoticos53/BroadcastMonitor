using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Broadcast.Contracts;
using Broadcast.Core;

namespace Broadcast.Infrastructure.Catalog;

public sealed class JsonDeviceCatalogLoader(DeviceCatalogOptions options) : IDeviceCatalogProvider
{
    private static readonly Regex SlugRegex = new("^[a-zA-Z0-9_-]{1,64}$", RegexOptions.Compiled);

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };

    public async Task<IReadOnlyList<DeviceBlueprint>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(options.CatalogDirectory))
        {
            return [];
        }

        var rootPath = GetNormalizedRootPath();
        var results = new List<DeviceBlueprint>();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var filePath in Directory.EnumerateFiles(rootPath, "*.json", SearchOption.TopDirectoryOnly)
                     .OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var blueprint = await LoadFileAsync(filePath, cancellationToken).ConfigureAwait(false);
            if (!seenIds.Add(blueprint.Id))
            {
                throw new InvalidDataException($"Duplicate device blueprint ID '{blueprint.Id}' in catalog.");
            }

            results.Add(blueprint);
        }

        return results
            .OrderBy(b => b.Role)
            .ThenBy(b => b.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public async Task<DeviceBlueprint?> GetByIdAsync(string blueprintId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(blueprintId) || !SlugRegex.IsMatch(blueprintId))
        {
            return null;
        }

        if (!Directory.Exists(options.CatalogDirectory))
        {
            return null;
        }

        var rootPath = GetNormalizedRootPath();
        var directCandidate = Path.GetFullPath(Path.Combine(rootPath, $"{blueprintId}.json"));
        if (!IsInsideDirectory(directCandidate, rootPath))
        {
            return null;
        }

        if (File.Exists(directCandidate))
        {
            var direct = await LoadFileAsync(directCandidate, cancellationToken).ConfigureAwait(false);
            if (string.Equals(direct.Id, blueprintId, StringComparison.OrdinalIgnoreCase))
            {
                return direct;
            }
        }

        var all = await GetAllAsync(cancellationToken).ConfigureAwait(false);
        return all.FirstOrDefault(b => string.Equals(b.Id, blueprintId, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<DeviceBlueprint> SaveAsync(DeviceBlueprint blueprint, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(blueprint);
        ValidateBlueprint(blueprint, $"{blueprint.Id}.json");

        Directory.CreateDirectory(options.CatalogDirectory);
        var rootPath = GetNormalizedRootPath();
        var targetPath = Path.GetFullPath(Path.Combine(rootPath, $"{blueprint.Id}.json"));
        if (!IsInsideDirectory(targetPath, rootPath))
        {
            throw new InvalidDataException($"Invalid blueprint path for '{blueprint.Id}'.");
        }

        var tempPath = $"{targetPath}.{Guid.NewGuid():N}.tmp";
        await using (var stream = File.Create(tempPath))
        {
            await JsonSerializer.SerializeAsync(stream, blueprint, SerializerOptions, cancellationToken)
                .ConfigureAwait(false);
        }

        File.Move(tempPath, targetPath, overwrite: true);
        return blueprint;
    }

    public Task<bool> DeleteAsync(string blueprintId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(blueprintId) || !SlugRegex.IsMatch(blueprintId))
        {
            return Task.FromResult(false);
        }

        if (!Directory.Exists(options.CatalogDirectory))
        {
            return Task.FromResult(false);
        }

        var rootPath = GetNormalizedRootPath();
        var targetPath = Path.GetFullPath(Path.Combine(rootPath, $"{blueprintId}.json"));
        if (!IsInsideDirectory(targetPath, rootPath) || !File.Exists(targetPath))
        {
            return Task.FromResult(false);
        }

        File.Delete(targetPath);
        return Task.FromResult(true);
    }

    private string GetNormalizedRootPath()
    {
        var full = Path.GetFullPath(options.CatalogDirectory);
        return full.EndsWith(Path.DirectorySeparatorChar)
            ? full
            : full + Path.DirectorySeparatorChar;
    }

    private static bool IsInsideDirectory(string candidateFullPath, string rootWithSeparator) =>
        candidateFullPath.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase);

    private static async Task<DeviceBlueprint> LoadFileAsync(string filePath, CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(filePath);
        var blueprint = await JsonSerializer.DeserializeAsync<DeviceBlueprint>(
                stream,
                SerializerOptions,
                cancellationToken)
            .ConfigureAwait(false);

        if (blueprint is null)
        {
            throw new InvalidDataException($"Catalog file '{Path.GetFileName(filePath)}' is empty or invalid.");
        }

        ValidateBlueprint(blueprint, filePath);
        return blueprint;
    }

    private static void ValidateBlueprint(DeviceBlueprint blueprint, string filePath)
    {
        var fileName = Path.GetFileName(filePath);
        if (string.IsNullOrWhiteSpace(blueprint.Id) || !SlugRegex.IsMatch(blueprint.Id))
        {
            throw new InvalidDataException($"Catalog file '{fileName}' has invalid blueprint Id '{blueprint.Id}'.");
        }

        if (string.IsNullOrWhiteSpace(blueprint.Name) ||
            string.IsNullOrWhiteSpace(blueprint.DriverType) ||
            string.IsNullOrWhiteSpace(blueprint.ControlProtocol) ||
            string.IsNullOrWhiteSpace(blueprint.Description))
        {
            throw new InvalidDataException($"Catalog file '{fileName}' is missing required fields (Name, DriverType, ControlProtocol, Description).");
        }

        if (blueprint.DefaultPort is < 0 or > 65535)
        {
            throw new InvalidDataException($"Catalog file '{fileName}' has invalid DefaultPort {blueprint.DefaultPort}.");
        }
    }
}
