using System.Text.Json;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;
using Microsoft.EntityFrameworkCore;

namespace Broadcast.Infrastructure.Persistence;

public sealed class SqliteTopologyRepository(AppDbContext dbContext) : ITopologyRepository
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    public async Task<TopologyLayout> GetAsync(CancellationToken cancellationToken = default)
    {
        var entity = await dbContext.TopologyLayouts
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == TopologyLayoutEntity.DefaultId, cancellationToken)
            .ConfigureAwait(false);

        if (entity is null)
        {
            return new TopologyLayout([], [], DateTimeOffset.UnixEpoch);
        }

        var payload = JsonSerializer.Deserialize<TopologyPayload>(entity.LayoutJson, SerializerOptions);
        return new TopologyLayout(
            Nodes: payload?.Nodes ?? [],
            Edges: payload?.Edges ?? [],
            UpdatedAt: entity.UpdatedAt);
    }

    public async Task<TopologyLayout> SaveAsync(TopologyLayout layout, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(layout);

        var normalizedNodes = layout.Nodes ?? [];
        var normalizedEdges = layout.Edges ?? [];
        var updatedAt = layout.UpdatedAt.ToUniversalTime();
        var json = JsonSerializer.Serialize(new TopologyPayload(normalizedNodes, normalizedEdges), SerializerOptions);

        var existing = await dbContext.TopologyLayouts
            .FirstOrDefaultAsync(e => e.Id == TopologyLayoutEntity.DefaultId, cancellationToken)
            .ConfigureAwait(false);

        if (existing is null)
        {
            await dbContext.TopologyLayouts.AddAsync(
                    new TopologyLayoutEntity
                    {
                        Id = TopologyLayoutEntity.DefaultId,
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

        return new TopologyLayout(normalizedNodes, normalizedEdges, updatedAt);
    }

    private sealed record TopologyPayload(
        IReadOnlyList<TopologyNodePosition> Nodes,
        IReadOnlyList<TopologyEdge> Edges);
}
