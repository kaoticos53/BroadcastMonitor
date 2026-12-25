using System.Text.Json;
using System.Text.Json.Serialization;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;
using Microsoft.EntityFrameworkCore;

namespace Broadcast.Infrastructure.Persistence;

public sealed class SqliteCustomPanelRepository(AppDbContext dbContext) : ICustomPanelRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public async Task<IReadOnlyList<CustomPanelDefinition>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var entities = await dbContext.CustomPanels
            .AsNoTracking()
            .OrderBy(e => e.ViewOrder)
            .ThenBy(e => e.Name)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return entities.Select(ToDomain).ToArray();
    }

    public async Task<CustomPanelDefinition?> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        var entity = await dbContext.CustomPanels
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == id.Trim(), cancellationToken)
            .ConfigureAwait(false);

        return entity is null ? null : ToDomain(entity);
    }

    public async Task<CustomPanelDefinition> UpsertAsync(
        CustomPanelDefinition panel,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(panel);
        var now = panel.UpdatedAt ?? DateTimeOffset.UtcNow;
        var widgetsJson = JsonSerializer.Serialize(panel.Widgets ?? [], JsonOptions);

        var existing = await dbContext.CustomPanels
            .FirstOrDefaultAsync(e => e.Id == panel.Id, cancellationToken)
            .ConfigureAwait(false);

        if (existing is null)
        {
            existing = new CustomPanelEntity
            {
                Id = panel.Id,
                Name = panel.Name,
                Scope = panel.Scope,
                LayoutMode = panel.LayoutMode,
                DeviceId = panel.DeviceId,
                BlueprintId = panel.BlueprintId,
                IsTemplate = panel.IsTemplate,
                ViewOrder = panel.ViewOrder,
                Description = panel.Description,
                WidgetsJson = widgetsJson,
                UpdatedAt = now
            };
            dbContext.CustomPanels.Add(existing);
        }
        else
        {
            existing.Name = panel.Name;
            existing.Scope = panel.Scope;
            existing.LayoutMode = panel.LayoutMode;
            existing.DeviceId = panel.DeviceId;
            existing.BlueprintId = panel.BlueprintId;
            existing.IsTemplate = panel.IsTemplate;
            existing.ViewOrder = panel.ViewOrder;
            existing.Description = panel.Description;
            existing.WidgetsJson = widgetsJson;
            existing.UpdatedAt = now;
        }

        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return ToDomain(existing);
    }

    public async Task<bool> DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(id)) return false;
        var existing = await dbContext.CustomPanels
            .FirstOrDefaultAsync(e => e.Id == id.Trim(), cancellationToken)
            .ConfigureAwait(false);
        if (existing is null) return false;

        dbContext.CustomPanels.Remove(existing);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    private static CustomPanelDefinition ToDomain(CustomPanelEntity entity)
    {
        var widgets = JsonSerializer.Deserialize<List<CustomWidgetDefinition>>(entity.WidgetsJson, JsonOptions) ?? [];
        return new CustomPanelDefinition(
            Id: entity.Id,
            Name: entity.Name,
            Scope: entity.Scope,
            LayoutMode: entity.LayoutMode,
            DeviceId: entity.DeviceId,
            BlueprintId: entity.BlueprintId,
            IsTemplate: entity.IsTemplate,
            ViewOrder: entity.ViewOrder,
            Description: entity.Description,
            Widgets: widgets,
            UpdatedAt: entity.UpdatedAt);
    }
}
