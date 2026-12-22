using Broadcast.Contracts.Persistence;
using Broadcast.Core;
using Microsoft.EntityFrameworkCore;

namespace Broadcast.Infrastructure.Persistence;

public sealed class SqliteNotificationChannelRepository(AppDbContext dbContext) : INotificationChannelRepository
{
    public async Task<IReadOnlyList<NotificationChannelConfig>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var entities = await dbContext.NotificationChannels
            .AsNoTracking()
            .OrderBy(e => e.Name)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return entities.Select(ToModel).ToArray();
    }

    public async Task<NotificationChannelConfig?> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        var entity = await dbContext.NotificationChannels
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == id, cancellationToken)
            .ConfigureAwait(false);

        return entity is null ? null : ToModel(entity);
    }

    public async Task UpsertAsync(NotificationChannelConfig channel, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(channel);

        var existing = await dbContext.NotificationChannels
            .FirstOrDefaultAsync(e => e.Id == channel.Id, cancellationToken)
            .ConfigureAwait(false);

        if (existing is null)
        {
            dbContext.NotificationChannels.Add(ToEntity(channel));
        }
        else
        {
            existing.Name = channel.Name;
            existing.Kind = (int)channel.Kind;
            existing.TargetUrlOrHost = channel.TargetUrlOrHost;
            existing.Port = channel.Port;
            existing.MinSeverity = (int)channel.MinSeverity;
            existing.SuppressDownstream = channel.SuppressDownstream;
            existing.CooldownSeconds = channel.CooldownSeconds;
            existing.Enabled = channel.Enabled;
            existing.UpdatedAt = channel.UpdatedAt;
        }

        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        var entity = await dbContext.NotificationChannels
            .FirstOrDefaultAsync(e => e.Id == id, cancellationToken)
            .ConfigureAwait(false);

        if (entity is null)
        {
            return false;
        }

        dbContext.NotificationChannels.Remove(entity);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    private static NotificationChannelConfig ToModel(NotificationChannelEntity e) =>
        new(
            Id: e.Id,
            Name: e.Name,
            Kind: (NotificationChannelKind)e.Kind,
            TargetUrlOrHost: e.TargetUrlOrHost,
            Port: e.Port,
            MinSeverity: (AlarmSeverity)e.MinSeverity,
            SuppressDownstream: e.SuppressDownstream,
            CooldownSeconds: e.CooldownSeconds,
            Enabled: e.Enabled,
            UpdatedAt: e.UpdatedAt);

    private static NotificationChannelEntity ToEntity(NotificationChannelConfig c) =>
        new()
        {
            Id = c.Id,
            Name = c.Name,
            Kind = (int)c.Kind,
            TargetUrlOrHost = c.TargetUrlOrHost,
            Port = c.Port,
            MinSeverity = (int)c.MinSeverity,
            SuppressDownstream = c.SuppressDownstream,
            CooldownSeconds = c.CooldownSeconds,
            Enabled = c.Enabled,
            UpdatedAt = c.UpdatedAt
        };
}
