using Broadcast.Contracts.Persistence;
using Broadcast.Core;
using Microsoft.EntityFrameworkCore;

namespace Broadcast.Infrastructure.Persistence;

public sealed class SqlitePortLabelRepository(
    AppDbContext dbContext,
    TimeProvider? timeProvider = null) : IPortLabelRepository
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public static string BuildKey(
        string deviceId,
        RouterPortDirection direction,
        string level,
        int portIndex) =>
        $"{deviceId}|{direction}|{SignalLabelResolver.NormalizeLevel(level).ToUpperInvariant()}|{portIndex}";

    public async Task<IReadOnlyList<PortLabelConfig>> GetByDeviceAsync(
        string deviceId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);

        var entities = await dbContext.PortLabels
            .AsNoTracking()
            .Where(e => e.DeviceId == deviceId)
            .OrderBy(e => e.Level)
            .ThenBy(e => e.Direction)
            .ThenBy(e => e.PortIndex)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return entities.Select(ToDomain).ToArray();
    }

    public async Task<IReadOnlyList<PortLabelConfig>> GetAllAsync(
        CancellationToken cancellationToken = default)
    {
        var entities = await dbContext.PortLabels
            .AsNoTracking()
            .OrderBy(e => e.DeviceId)
            .ThenBy(e => e.Level)
            .ThenBy(e => e.Direction)
            .ThenBy(e => e.PortIndex)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return entities.Select(ToDomain).ToArray();
    }

    public async Task UpsertAsync(
        PortLabelConfig config,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentException.ThrowIfNullOrWhiteSpace(config.DeviceId);

        var normalizedLevel = SignalLabelResolver.NormalizeLevel(config.Level);
        var id = BuildKey(config.DeviceId, config.Direction, normalizedLevel, config.PortIndex);
        var now = config.UpdatedAt ?? _timeProvider.GetUtcNow();
        var cleanedLabel = string.IsNullOrWhiteSpace(config.FixedLabel) ? null : config.FixedLabel.Trim();

        var existing = await dbContext.PortLabels
            .FirstOrDefaultAsync(e => e.Id == id, cancellationToken)
            .ConfigureAwait(false);

        if (existing is null)
        {
            await dbContext.PortLabels.AddAsync(new PortLabelEntity
            {
                Id = id,
                DeviceId = config.DeviceId,
                Direction = config.Direction,
                Level = normalizedLevel,
                PortIndex = config.PortIndex,
                FixedLabel = cleanedLabel,
                Mode = config.Mode,
                UpdatedAt = now
            }, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            existing.Level = normalizedLevel;
            existing.FixedLabel = cleanedLabel;
            existing.Mode = config.Mode;
            existing.UpdatedAt = now;
        }

        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> DeleteAsync(
        string deviceId,
        RouterPortDirection direction,
        string level,
        int portIndex,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);

        var id = BuildKey(deviceId, direction, level, portIndex);
        var existing = await dbContext.PortLabels
            .FirstOrDefaultAsync(e => e.Id == id, cancellationToken)
            .ConfigureAwait(false);

        if (existing is null)
        {
            return false;
        }

        dbContext.PortLabels.Remove(existing);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    private static PortLabelConfig ToDomain(PortLabelEntity entity) =>
        new(
            DeviceId: entity.DeviceId,
            Direction: entity.Direction,
            Level: entity.Level,
            PortIndex: entity.PortIndex,
            FixedLabel: entity.FixedLabel,
            Mode: entity.Mode,
            UpdatedAt: entity.UpdatedAt);
}
