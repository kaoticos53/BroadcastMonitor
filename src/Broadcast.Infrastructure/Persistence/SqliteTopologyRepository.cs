using System.Text.Json;
using System.Text.Json.Serialization;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;
using Microsoft.EntityFrameworkCore;

namespace Broadcast.Infrastructure.Persistence;

public sealed class SqliteTopologyRepository(AppDbContext dbContext) : ITopologyRepository
{
    private const string DefaultName = "Default";

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public async Task<TopologyLayout> GetAsync(CancellationToken cancellationToken = default)
    {
        var layout = await GetByIdAsync(TopologyLayoutEntity.DefaultId, cancellationToken)
            .ConfigureAwait(false);

        return layout ?? CreateEmptyDefault();
    }

    public Task<TopologyLayout> SaveAsync(TopologyLayout layout, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(layout);
        var id = string.IsNullOrWhiteSpace(layout.Id) ? TopologyLayoutEntity.DefaultId : layout.Id.Trim();
        return SaveAsync(id, layout, cancellationToken);
    }

    public async Task<IReadOnlyList<TopologySummary>> ListAsync(CancellationToken cancellationToken = default)
    {
        var entities = await dbContext.TopologyLayouts
            .AsNoTracking()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var summaries = new List<TopologySummary>(entities.Count + 1);
        var hasDefault = false;

        foreach (var entity in entities)
        {
            if (string.Equals(entity.Id, TopologyLayoutEntity.DefaultId, StringComparison.Ordinal))
            {
                hasDefault = true;
            }

            var payload = DeserializePayload(entity.LayoutJson);
            var name = ResolveName(entity.Id, payload?.Name);
            summaries.Add(new TopologySummary(
                Id: entity.Id,
                Name: name,
                Description: payload?.Description,
                NodeCount: payload?.Nodes?.Count ?? 0,
                EdgeCount: payload?.Edges?.Count ?? 0,
                UpdatedAt: entity.UpdatedAt,
                ParentTopologyId: NormalizeOptionalId(payload?.ParentTopologyId),
                ViewLevel: payload?.ViewLevel ?? TopologyViewLevel.Detail));
        }

        if (!hasDefault)
        {
            summaries.Add(new TopologySummary(
                Id: TopologyLayoutEntity.DefaultId,
                Name: DefaultName,
                Description: null,
                NodeCount: 0,
                EdgeCount: 0,
                UpdatedAt: DateTimeOffset.UnixEpoch));
        }

        return summaries
            .OrderBy(s => string.Equals(s.Id, TopologyLayoutEntity.DefaultId, StringComparison.Ordinal) ? 0 : 1)
            .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public async Task<TopologyLayout?> GetByIdAsync(string topologyId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(topologyId);
        var normalizedId = topologyId.Trim();

        var entity = await dbContext.TopologyLayouts
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == normalizedId, cancellationToken)
            .ConfigureAwait(false);

        if (entity is null)
        {
            return null;
        }

        var payload = DeserializePayload(entity.LayoutJson);
        return new TopologyLayout(
            Nodes: payload?.Nodes ?? [],
            Edges: payload?.Edges ?? [],
            UpdatedAt: entity.UpdatedAt,
            Id: entity.Id,
            Name: ResolveName(entity.Id, payload?.Name),
            Description: payload?.Description,
            ParentTopologyId: NormalizeOptionalId(payload?.ParentTopologyId),
            ViewLevel: payload?.ViewLevel ?? TopologyViewLevel.Detail);
    }

    public async Task<TopologyLayout> SaveAsync(string topologyId, TopologyLayout layout, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(topologyId);
        ArgumentNullException.ThrowIfNull(layout);

        var normalizedId = topologyId.Trim();
        var normalizedNodes = layout.Nodes ?? [];
        var normalizedEdges = layout.Edges ?? [];
        var resolvedName = ResolveName(normalizedId, layout.Name);
        var description = string.IsNullOrWhiteSpace(layout.Description) ? null : layout.Description.Trim();
        var parentTopologyId = NormalizeOptionalId(layout.ParentTopologyId);
        var updatedAt = layout.UpdatedAt.ToUniversalTime();

        var json = JsonSerializer.Serialize(
            new TopologyPayload(normalizedNodes, normalizedEdges, resolvedName, description, parentTopologyId, layout.ViewLevel),
            SerializerOptions);

        var existing = await dbContext.TopologyLayouts
            .FirstOrDefaultAsync(e => e.Id == normalizedId, cancellationToken)
            .ConfigureAwait(false);

        if (existing is null)
        {
            await dbContext.TopologyLayouts.AddAsync(
                    new TopologyLayoutEntity
                    {
                        Id = normalizedId,
                        LayoutJson = json,
                        UpdatedAt = updatedAt
                    },
                    cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            existing.LayoutJson = json;
            existing.UpdatedAt = updatedAt;
        }

        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return new TopologyLayout(normalizedNodes, normalizedEdges, updatedAt, normalizedId, resolvedName, description, parentTopologyId, layout.ViewLevel);
    }

    public async Task<bool> DeleteAsync(string topologyId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(topologyId);
        var normalizedId = topologyId.Trim();

        var existing = await dbContext.TopologyLayouts
            .FirstOrDefaultAsync(e => e.Id == normalizedId, cancellationToken)
            .ConfigureAwait(false);

        if (existing is null)
        {
            return false;
        }

        dbContext.TopologyLayouts.Remove(existing);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    private static TopologyLayout CreateEmptyDefault() =>
        new([], [], DateTimeOffset.UnixEpoch, TopologyLayoutEntity.DefaultId, DefaultName);

    private static TopologyPayload? DeserializePayload(string json) =>
        JsonSerializer.Deserialize<TopologyPayload>(json, SerializerOptions);

    private static string ResolveName(string id, string? name)
    {
        if (!string.IsNullOrWhiteSpace(name))
        {
            return name.Trim();
        }

        return string.Equals(id, TopologyLayoutEntity.DefaultId, StringComparison.Ordinal)
            ? DefaultName
            : id;
    }

    private static string? NormalizeOptionalId(string? id) =>
        string.IsNullOrWhiteSpace(id) ? null : id.Trim();

    private sealed record TopologyPayload(
        IReadOnlyList<TopologyNodePosition>? Nodes,
        IReadOnlyList<TopologyEdge>? Edges,
        string? Name = null,
        string? Description = null,
        string? ParentTopologyId = null,
        TopologyViewLevel ViewLevel = TopologyViewLevel.Detail);
}
