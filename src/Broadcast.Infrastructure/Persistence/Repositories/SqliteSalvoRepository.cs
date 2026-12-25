using System.Text.Json;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;
using Microsoft.EntityFrameworkCore;

namespace Broadcast.Infrastructure.Persistence;

public sealed class SqliteSalvoRepository(
    AppDbContext dbContext,
    TimeProvider? timeProvider = null) : ISalvoRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public async Task<IReadOnlyList<RoutingSalvo>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var entities = await dbContext.Salvos
            .AsNoTracking()
            .OrderBy(s => s.Name)
            .ThenBy(s => s.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return entities.Select(ToDomain).ToArray();
    }

    public async Task<RoutingSalvo?> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        var entity = await dbContext.Salvos
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == id, cancellationToken)
            .ConfigureAwait(false);

        return entity is null ? null : ToDomain(entity);
    }

    public async Task<RoutingSalvo> UpsertAsync(RoutingSalvo salvo, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(salvo);
        ArgumentException.ThrowIfNullOrWhiteSpace(salvo.Id);
        ArgumentException.ThrowIfNullOrWhiteSpace(salvo.Name);

        var now = salvo.UpdatedAt ?? _timeProvider.GetUtcNow();
        var entriesJson = JsonSerializer.Serialize(salvo.Entries ?? Array.Empty<SalvoEntry>(), JsonOptions);

        var existing = await dbContext.Salvos
            .FirstOrDefaultAsync(s => s.Id == salvo.Id, cancellationToken)
            .ConfigureAwait(false);

        if (existing is null)
        {
            existing = new SalvoEntity
            {
                Id = salvo.Id,
                Name = salvo.Name,
                Description = salvo.Description,
                EntriesJson = entriesJson,
                UpdatedAt = now
            };
            await dbContext.Salvos.AddAsync(existing, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            existing.Name = salvo.Name;
            existing.Description = salvo.Description;
            existing.EntriesJson = entriesJson;
            existing.UpdatedAt = now;
        }

        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return ToDomain(existing);
    }

    public async Task<bool> DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        var existing = await dbContext.Salvos
            .FirstOrDefaultAsync(s => s.Id == id, cancellationToken)
            .ConfigureAwait(false);

        if (existing is null)
        {
            return false;
        }

        dbContext.Salvos.Remove(existing);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    private static RoutingSalvo ToDomain(SalvoEntity entity)
    {
        var entries = JsonSerializer.Deserialize<List<SalvoEntry>>(entity.EntriesJson, JsonOptions) ?? [];
        return new RoutingSalvo(
            Id: entity.Id,
            Name: entity.Name,
            Entries: entries,
            Description: entity.Description,
            UpdatedAt: entity.UpdatedAt);
    }
}
