using System.Text.RegularExpressions;
using Broadcast.Api.Security;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;

namespace Broadcast.Api.Endpoints;

public static class CustomPanelEndpoints
{
    private static readonly Regex PanelSlugRegex = new("^[a-zA-Z0-9_-]{1,128}$", RegexOptions.Compiled);

    public static IEndpointRouteBuilder MapCustomPanelEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/panels");

        group.MapGet("/", GetPanelsAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        group.MapGet("/{id}", GetPanelByIdAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        group.MapPut("/{id}", SavePanelAsync).RequireAuthorization(BroadcastPolicies.Admin);
        group.MapPost("/{templateId}/instantiate", InstantiateTemplateAsync).RequireAuthorization(BroadcastPolicies.Admin);
        group.MapDelete("/{id}", DeletePanelAsync).RequireAuthorization(BroadcastPolicies.Admin);

        return app;
    }

    private static async Task<IResult> GetPanelsAsync(
        string? deviceId,
        bool? templatesOnly,
        ICustomPanelRepository repository,
        CancellationToken cancellationToken)
    {
        var all = await repository.GetAllAsync(cancellationToken).ConfigureAwait(false);
        var filtered = all.AsEnumerable();
        if (templatesOnly == true)
        {
            filtered = filtered.Where(p => p.IsTemplate);
        }
        if (!string.IsNullOrWhiteSpace(deviceId))
        {
            filtered = filtered.Where(p => string.Equals(p.DeviceId, deviceId.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        return Results.Ok(filtered.ToArray());
    }

    private static async Task<IResult> GetPanelByIdAsync(
        string id,
        ICustomPanelRepository repository,
        CancellationToken cancellationToken)
    {
        var panel = await repository.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        return panel is null
            ? Results.NotFound(new { error = $"Panel '{id}' was not found." })
            : Results.Ok(panel);
    }

    private static async Task<IResult> SavePanelAsync(
        string id,
        CustomPanelDefinition panel,
        ICustomPanelRepository repository,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!PanelSlugRegex.IsMatch(id))
        {
            return Results.BadRequest(new { error = "Panel id must match ^[a-zA-Z0-9_-]{1,128}$." });
        }

        if (string.IsNullOrWhiteSpace(panel.Name))
        {
            return Results.BadRequest(new { error = "Panel name is required." });
        }

        var normalized = panel with
        {
            Id = id,
            Name = panel.Name.Trim(),
            UpdatedAt = timeProvider.GetUtcNow()
        };

        var saved = await repository.UpsertAsync(normalized, cancellationToken).ConfigureAwait(false);
        await AuditLogHelper.RecordAsync(
                auditLogRepository,
                httpContext,
                timeProvider,
                "CUSTOM_PANEL_SAVE",
                id,
                $"Saved custom panel '{saved.Name}' ({saved.LayoutMode}, {saved.Widgets?.Count ?? 0} widgets)",
                succeeded: true,
                cancellationToken)
            .ConfigureAwait(false);

        return Results.Ok(saved);
    }

    private static async Task<IResult> InstantiateTemplateAsync(
        string templateId,
        string? deviceId,
        string? name,
        ICustomPanelRepository repository,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var template = await repository.GetByIdAsync(templateId, cancellationToken).ConfigureAwait(false);
        if (template is null)
        {
            return Results.NotFound(new { error = $"Template '{templateId}' was not found." });
        }

        var targetDeviceId = string.IsNullOrWhiteSpace(deviceId) ? null : deviceId.Trim();
        var newId = $"panel-{Guid.NewGuid():N}"[..18];
        var remappedWidgets = (template.Widgets ?? []).Select(w => w with
        {
            Id = $"w-{Guid.NewGuid():N}"[..12],
            Binding = targetDeviceId is not null
                ? w.Binding with { DeviceId = targetDeviceId }
                : w.Binding
        }).ToArray();

        var instance = template with
        {
            Id = newId,
            Name = string.IsNullOrWhiteSpace(name) ? $"{template.Name}" : name.Trim(),
            Scope = targetDeviceId is not null ? PanelScope.Device : template.Scope,
            DeviceId = targetDeviceId,
            IsTemplate = false,
            Widgets = remappedWidgets,
            UpdatedAt = timeProvider.GetUtcNow()
        };

        var saved = await repository.UpsertAsync(instance, cancellationToken).ConfigureAwait(false);
        await AuditLogHelper.RecordAsync(
                auditLogRepository,
                httpContext,
                timeProvider,
                "CUSTOM_PANEL_INSTANTIATE",
                saved.Id,
                $"Instantiated panel '{saved.Name}' from template '{templateId}'",
                succeeded: true,
                cancellationToken)
            .ConfigureAwait(false);

        return Results.Created($"/api/panels/{saved.Id}", saved);
    }

    private static async Task<IResult> DeletePanelAsync(
        string id,
        ICustomPanelRepository repository,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var deleted = await repository.DeleteAsync(id, cancellationToken).ConfigureAwait(false);
        if (!deleted)
        {
            return Results.NotFound(new { error = $"Panel '{id}' was not found." });
        }

        await AuditLogHelper.RecordAsync(
                auditLogRepository,
                httpContext,
                timeProvider,
                "CUSTOM_PANEL_DELETE",
                id,
                $"Deleted custom panel '{id}'",
                succeeded: true,
                cancellationToken)
            .ConfigureAwait(false);

        return Results.NoContent();
    }
}
