using System.Text.Json;
using System.Text.Json.Serialization;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;
using Microsoft.EntityFrameworkCore;

namespace Broadcast.Infrastructure.Persistence;

public sealed class SqlitePlantPresetRepository(AppDbContext dbContext) : IPlantPresetRepository
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public async Task<IReadOnlyList<PlantPresetSummary>> ListAsync(CancellationToken cancellationToken = default)
    {
        var entities = await dbContext.PlantPresets
            .AsNoTracking()
            .OrderByDescending(e => e.UpdatedAt)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return entities
            .Select(e => ToSummary(e.Id, e.Name, e.Description, DeserializeBundle(e.BundleJson), e.UpdatedAt))
            .ToArray();
    }

    public async Task<PlantPreset?> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        var normalizedId = id.Trim();

        var entity = await dbContext.PlantPresets
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == normalizedId, cancellationToken)
            .ConfigureAwait(false);

        if (entity is null)
        {
            return null;
        }

        return new PlantPreset(
            Id: entity.Id,
            Name: entity.Name,
            Description: entity.Description,
            Bundle: DeserializeBundle(entity.BundleJson),
            UpdatedAt: entity.UpdatedAt);
    }

    public async Task<PlantPresetSummary> SaveAsync(PlantPreset preset, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(preset);
        ArgumentException.ThrowIfNullOrWhiteSpace(preset.Id);
        ArgumentException.ThrowIfNullOrWhiteSpace(preset.Name);

        var normalizedId = preset.Id.Trim();
        var normalizedName = preset.Name.Trim();
        var normalizedDescription = string.IsNullOrWhiteSpace(preset.Description) ? null : preset.Description.Trim();
        var updatedAt = preset.UpdatedAt.ToUniversalTime();
        var json = JsonSerializer.Serialize(preset.Bundle, SerializerOptions);

        var existing = await dbContext.PlantPresets
            .FirstOrDefaultAsync(e => e.Id == normalizedId, cancellationToken)
            .ConfigureAwait(false);

        if (existing is null)
        {
            await dbContext.PlantPresets.AddAsync(
                    new PlantPresetEntity
                    {
                        Id = normalizedId,
                        Name = normalizedName,
                        Description = normalizedDescription,
                        BundleJson = json,
                        UpdatedAt = updatedAt
                    },
                    cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            existing.Name = normalizedName;
            existing.Description = normalizedDescription;
            existing.BundleJson = json;
            existing.UpdatedAt = updatedAt;
        }

        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return ToSummary(normalizedId, normalizedName, normalizedDescription, preset.Bundle, updatedAt);
    }

    public async Task<bool> DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        var normalizedId = id.Trim();

        var existing = await dbContext.PlantPresets
            .FirstOrDefaultAsync(e => e.Id == normalizedId, cancellationToken)
            .ConfigureAwait(false);

        if (existing is null)
        {
            return false;
        }

        dbContext.PlantPresets.Remove(existing);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    private static PlantConfigurationBundle DeserializeBundle(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<PlantConfigurationBundle>(json, SerializerOptions)
                ?? new PlantConfigurationBundle([], [], [], [], []);
        }
        catch
        {
            return new PlantConfigurationBundle([], [], [], [], []);
        }
    }

    private static PlantPresetSummary ToSummary(
        string id,
        string name,
        string? description,
        PlantConfigurationBundle bundle,
        DateTimeOffset updatedAt) =>
        new(
            Id: id,
            Name: name,
            Description: description,
            DeviceCount: bundle.Devices?.Count ?? 0,
            TopologyCount: bundle.Topologies?.Count ?? 0,
            SalvoCount: bundle.Salvos?.Count ?? 0,
            RuleCount: bundle.AutomationRules?.Count ?? 0,
            UpdatedAt: updatedAt);
}
