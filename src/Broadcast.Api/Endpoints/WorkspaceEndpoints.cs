using System.Text.RegularExpressions;
using Broadcast.Api.Hubs;
using Broadcast.Api.Models;
using Broadcast.Api.Security;
using Broadcast.Contracts;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;
using Microsoft.AspNetCore.SignalR;

namespace Broadcast.Api.Endpoints;

public static class WorkspaceEndpoints
{
    private static readonly Regex SlugRegex = new("^[a-zA-Z0-9_-]{1,64}$", RegexOptions.Compiled);

    public static IEndpointRouteBuilder MapWorkspaceEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/workspaces");

        group.MapGet("/", ListWorkspacesAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        group.MapGet("/current/export", ExportCurrentAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        group.MapPost("/", SaveCurrentAsPresetAsync).RequireAuthorization(BroadcastPolicies.Admin);
        group.MapPost("/{id}/load", LoadPresetAsync).RequireAuthorization(BroadcastPolicies.Admin);
        group.MapPost("/import", ImportWorkspaceAsync).RequireAuthorization(BroadcastPolicies.Admin);
        group.MapPost("/new-empty", ResetEmptyAsync).RequireAuthorization(BroadcastPolicies.Admin);
        group.MapDelete("/{id}", DeletePresetAsync).RequireAuthorization(BroadcastPolicies.Admin);

        return app;
    }

    private static async Task<IResult> ListWorkspacesAsync(
        IPlantPresetRepository presetRepository,
        CancellationToken cancellationToken)
    {
        var list = await presetRepository.ListAsync(cancellationToken).ConfigureAwait(false);
        return Results.Ok(list);
    }

    private static async Task<IResult> ExportCurrentAsync(
        IDeviceConfigurationRepository configRepository,
        ITopologyRepository topologyRepository,
        IPortLabelRepository portLabelRepository,
        ISalvoRepository salvoRepository,
        IAutomationRuleRepository automationRuleRepository,
        CancellationToken cancellationToken)
    {
        var bundle = await CaptureCurrentBundleAsync(
                configRepository, topologyRepository, portLabelRepository,
                salvoRepository, automationRuleRepository, cancellationToken)
            .ConfigureAwait(false);
        return Results.Ok(bundle);
    }

    private static async Task<IResult> SaveCurrentAsPresetAsync(
        SaveWorkspacePresetRequest request,
        IPlantPresetRepository presetRepository,
        IDeviceConfigurationRepository configRepository,
        ITopologyRepository topologyRepository,
        IPortLabelRepository portLabelRepository,
        ISalvoRepository salvoRepository,
        IAutomationRuleRepository automationRuleRepository,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return Results.BadRequest(new { error = "Preset name is required." });
        }

        var id = string.IsNullOrWhiteSpace(request.Id)
            ? ToSlug(request.Name)
            : request.Id.Trim();

        if (!SlugRegex.IsMatch(id))
        {
            return Results.BadRequest(new { error = "Preset id must match ^[a-zA-Z0-9_-]{1,64}$." });
        }

        var bundle = await CaptureCurrentBundleAsync(
                configRepository, topologyRepository, portLabelRepository,
                salvoRepository, automationRuleRepository, cancellationToken)
            .ConfigureAwait(false);

        var saved = await presetRepository.SaveAsync(
                new PlantPreset(id, request.Name.Trim(), request.Description, bundle, timeProvider.GetUtcNow()),
                cancellationToken)
            .ConfigureAwait(false);

        await AuditLogHelper.RecordAsync(
                auditLogRepository, httpContext, timeProvider,
                "WORKSPACE_SAVE", saved.Id,
                $"name={saved.Name} devices={saved.DeviceCount} topologies={saved.TopologyCount}",
                succeeded: true, cancellationToken)
            .ConfigureAwait(false);

        return Results.Ok(saved);
    }

    private static async Task<IResult> LoadPresetAsync(
        string id,
        IPlantPresetRepository presetRepository,
        IDeviceManager deviceManager,
        IDeviceConfigurationRepository configRepository,
        IDeviceRepository deviceRepository,
        ITopologyRepository topologyRepository,
        IPortLabelRepository portLabelRepository,
        ISalvoRepository salvoRepository,
        IAutomationRuleRepository automationRuleRepository,
        IAutomationEngine automationEngine,
        IHubContext<MonitoringHub> hubContext,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!SlugRegex.IsMatch(id))
        {
            return Results.BadRequest(new { error = "Preset id must match ^[a-zA-Z0-9_-]{1,64}$." });
        }

        var preset = await presetRepository.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        if (preset is null)
        {
            return Results.NotFound(new { error = $"Workspace preset '{id}' was not found." });
        }

        var result = await ApplyBundleAsync(
                preset.Id, preset.Name, preset.Bundle,
                deviceManager, configRepository, deviceRepository,
                topologyRepository, portLabelRepository, salvoRepository,
                automationRuleRepository, automationEngine, hubContext,
                timeProvider, cancellationToken)
            .ConfigureAwait(false);

        await AuditLogHelper.RecordAsync(
                auditLogRepository, httpContext, timeProvider,
                "WORKSPACE_LOAD", preset.Id,
                $"devices={result.DevicesApplied} topologies={result.TopologiesApplied}",
                succeeded: true, cancellationToken)
            .ConfigureAwait(false);

        return Results.Ok(result);
    }

    private static async Task<IResult> ImportWorkspaceAsync(
        ImportWorkspaceRequest request,
        IPlantPresetRepository presetRepository,
        IDeviceManager deviceManager,
        IDeviceConfigurationRepository configRepository,
        IDeviceRepository deviceRepository,
        ITopologyRepository topologyRepository,
        IPortLabelRepository portLabelRepository,
        ISalvoRepository salvoRepository,
        IAutomationRuleRepository automationRuleRepository,
        IAutomationEngine automationEngine,
        IHubContext<MonitoringHub> hubContext,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (request.Bundle is null)
        {
            return Results.BadRequest(new { error = "Bundle payload is required." });
        }

        var presetId = "imported";
        var presetName = string.IsNullOrWhiteSpace(request.SaveAsName) ? "Imported Workspace" : request.SaveAsName.Trim();

        if (!string.IsNullOrWhiteSpace(request.SaveAsName))
        {
            presetId = ToSlug(presetName);
            await presetRepository.SaveAsync(
                    new PlantPreset(presetId, presetName, request.Description, request.Bundle, timeProvider.GetUtcNow()),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        PlantPresetApplyResult? applyResult = null;
        if (request.ApplyNow)
        {
            applyResult = await ApplyBundleAsync(
                    presetId, presetName, request.Bundle,
                    deviceManager, configRepository, deviceRepository,
                    topologyRepository, portLabelRepository, salvoRepository,
                    automationRuleRepository, automationEngine, hubContext,
                    timeProvider, cancellationToken)
                .ConfigureAwait(false);
        }

        await AuditLogHelper.RecordAsync(
                auditLogRepository, httpContext, timeProvider,
                "WORKSPACE_IMPORT", presetId,
                $"saved={!string.IsNullOrWhiteSpace(request.SaveAsName)} applied={request.ApplyNow}",
                succeeded: true, cancellationToken)
            .ConfigureAwait(false);

        return Results.Ok(new { presetId, name = presetName, applied = request.ApplyNow, result = applyResult });
    }

    private static async Task<IResult> ResetEmptyAsync(
        IDeviceManager deviceManager,
        IDeviceConfigurationRepository configRepository,
        IDeviceRepository deviceRepository,
        ITopologyRepository topologyRepository,
        IPortLabelRepository portLabelRepository,
        ISalvoRepository salvoRepository,
        IAutomationRuleRepository automationRuleRepository,
        IAutomationEngine automationEngine,
        IHubContext<MonitoringHub> hubContext,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var emptyBundle = new PlantConfigurationBundle(
            Devices: [],
            Topologies: [new TopologyLayout([], [], timeProvider.GetUtcNow(), "default", "Default")],
            PortLabels: [],
            Salvos: [],
            AutomationRules: []);

        var result = await ApplyBundleAsync(
                "empty", "Proyecto en blanco", emptyBundle,
                deviceManager, configRepository, deviceRepository,
                topologyRepository, portLabelRepository, salvoRepository,
                automationRuleRepository, automationEngine, hubContext,
                timeProvider, cancellationToken)
            .ConfigureAwait(false);

        await AuditLogHelper.RecordAsync(
                auditLogRepository, httpContext, timeProvider,
                "WORKSPACE_RESET", "empty", "Reset workspace to empty",
                succeeded: true, cancellationToken)
            .ConfigureAwait(false);

        return Results.Ok(result);
    }

    private static async Task<IResult> DeletePresetAsync(
        string id,
        IPlantPresetRepository presetRepository,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!SlugRegex.IsMatch(id))
        {
            return Results.BadRequest(new { error = "Preset id must match ^[a-zA-Z0-9_-]{1,64}$." });
        }

        var deleted = await presetRepository.DeleteAsync(id, cancellationToken).ConfigureAwait(false);
        if (!deleted)
        {
            return Results.NotFound(new { error = $"Workspace preset '{id}' was not found." });
        }

        await AuditLogHelper.RecordAsync(
                auditLogRepository, httpContext, timeProvider,
                "WORKSPACE_DELETE", id, "Deleted workspace preset",
                succeeded: true, cancellationToken)
            .ConfigureAwait(false);

        return Results.NoContent();
    }

    private static async Task<PlantConfigurationBundle> CaptureCurrentBundleAsync(
        IDeviceConfigurationRepository configRepository,
        ITopologyRepository topologyRepository,
        IPortLabelRepository portLabelRepository,
        ISalvoRepository salvoRepository,
        IAutomationRuleRepository automationRuleRepository,
        CancellationToken cancellationToken)
    {
        var devices = await configRepository.GetAllAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        var summaries = await topologyRepository.ListAsync(cancellationToken).ConfigureAwait(false);
        var topologies = new List<TopologyLayout>(summaries.Count);

        foreach (var summary in summaries)
        {
            var layout = string.Equals(summary.Id, "default", StringComparison.Ordinal)
                ? await topologyRepository.GetAsync(cancellationToken).ConfigureAwait(false)
                : await topologyRepository.GetByIdAsync(summary.Id, cancellationToken).ConfigureAwait(false);
            if (layout is not null)
            {
                topologies.Add(layout);
            }
        }

        var portLabels = await portLabelRepository.GetAllAsync(cancellationToken).ConfigureAwait(false);
        var salvos = await salvoRepository.GetAllAsync(cancellationToken).ConfigureAwait(false);
        var rules = await automationRuleRepository.GetAllAsync(cancellationToken).ConfigureAwait(false);

        return new PlantConfigurationBundle(devices, topologies, portLabels, salvos, rules, SchemaVersion: 1);
    }

    private static async Task<PlantPresetApplyResult> ApplyBundleAsync(
        string presetId,
        string name,
        PlantConfigurationBundle bundle,
        IDeviceManager deviceManager,
        IDeviceConfigurationRepository configRepository,
        IDeviceRepository deviceRepository,
        ITopologyRepository topologyRepository,
        IPortLabelRepository portLabelRepository,
        ISalvoRepository salvoRepository,
        IAutomationRuleRepository automationRuleRepository,
        IAutomationEngine automationEngine,
        IHubContext<MonitoringHub> hubContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var warnings = new List<string>();
        var now = timeProvider.GetUtcNow();

        // 1. Stop and delete existing device configurations + orphaned device rows.
        var existingConfigs = await configRepository.GetAllAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        foreach (var cfg in existingConfigs)
        {
            await deviceManager.DeleteAndStopAsync(cfg.Id, cancellationToken).ConfigureAwait(false);
        }

        var existingDevices = await deviceRepository.GetAllAsync(cancellationToken).ConfigureAwait(false);
        foreach (var dev in existingDevices)
        {
            await deviceRepository.DeleteAsync(dev.Id, cancellationToken).ConfigureAwait(false);
        }

        // 2. Replace topologies (parents before children).
        var existingTopos = await topologyRepository.ListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var summary in existingTopos)
        {
            if (!string.Equals(summary.Id, "default", StringComparison.Ordinal))
            {
                await topologyRepository.DeleteAsync(summary.Id, cancellationToken).ConfigureAwait(false);
            }
        }

        var targetTopos = bundle.Topologies ?? [];
        var orderedTopos = OrderParentsFirst(targetTopos);
        var hasDefault = false;
        var toposApplied = 0;

        foreach (var layout in orderedTopos)
        {
            var id = string.IsNullOrWhiteSpace(layout.Id) ? "default" : layout.Id.Trim();
            if (string.Equals(id, "default", StringComparison.Ordinal)) hasDefault = true;
            await topologyRepository.SaveAsync(
                    id,
                    layout with { Id = id, UpdatedAt = now },
                    cancellationToken)
                .ConfigureAwait(false);
            toposApplied += 1;
        }

        if (!hasDefault)
        {
            await topologyRepository.SaveAsync(
                    "default",
                    new TopologyLayout([], [], now, "default", "Default"),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        // 3. Replace port labels, salvos, and automation rules.
        var existingLabels = await portLabelRepository.GetAllAsync(cancellationToken).ConfigureAwait(false);
        foreach (var lbl in existingLabels)
        {
            await portLabelRepository.DeleteAsync(lbl.DeviceId, lbl.Direction, lbl.Level, lbl.PortIndex, cancellationToken)
                .ConfigureAwait(false);
        }

        var labelsApplied = 0;
        foreach (var lbl in bundle.PortLabels ?? [])
        {
            await portLabelRepository.UpsertAsync(lbl with { UpdatedAt = now }, cancellationToken).ConfigureAwait(false);
            labelsApplied += 1;
        }

        var existingSalvos = await salvoRepository.GetAllAsync(cancellationToken).ConfigureAwait(false);
        foreach (var s in existingSalvos)
        {
            await salvoRepository.DeleteAsync(s.Id, cancellationToken).ConfigureAwait(false);
        }

        var salvosApplied = 0;
        foreach (var s in bundle.Salvos ?? [])
        {
            await salvoRepository.UpsertAsync(s with { UpdatedAt = now }, cancellationToken).ConfigureAwait(false);
            salvosApplied += 1;
        }

        var existingRules = await automationRuleRepository.GetAllAsync(cancellationToken).ConfigureAwait(false);
        foreach (var r in existingRules)
        {
            await automationRuleRepository.DeleteAsync(r.Id, cancellationToken).ConfigureAwait(false);
        }

        var rulesApplied = 0;
        foreach (var r in bundle.AutomationRules ?? [])
        {
            await automationRuleRepository.UpsertAsync(r with { UpdatedAt = now }, cancellationToken).ConfigureAwait(false);
            rulesApplied += 1;
        }

        // 4. Upsert and start devices from bundle (collect non-fatal warnings).
        var devicesApplied = 0;
        foreach (var cfg in bundle.Devices ?? [])
        {
            try
            {
                await deviceManager.UpsertAndApplyAsync(cfg, cancellationToken).ConfigureAwait(false);
                devicesApplied += 1;
            }
            catch (Exception ex)
            {
                warnings.Add($"Device '{cfg.Id}': {ex.Message}");
            }
        }

        automationEngine.NotifyRulesChanged();

        await hubContext.Clients.All
            .SendAsync(
                MonitoringHubEvents.TopologyUpdated,
                new TopologyUpdatedNotification("default", "Default", Deleted: false, now),
                cancellationToken)
            .ConfigureAwait(false);

        return new PlantPresetApplyResult(
            PresetId: presetId,
            Name: name,
            DevicesApplied: devicesApplied,
            TopologiesApplied: toposApplied,
            PortLabelsApplied: labelsApplied,
            SalvosApplied: salvosApplied,
            RulesApplied: rulesApplied,
            Warnings: warnings,
            AppliedAt: now);
    }

    private static IReadOnlyList<TopologyLayout> OrderParentsFirst(IReadOnlyList<TopologyLayout> layouts)
    {
        var byId = layouts
            .Where(l => !string.IsNullOrWhiteSpace(l.Id))
            .ToDictionary(l => l.Id, StringComparer.Ordinal);
        var result = new List<TopologyLayout>(layouts.Count);
        var visited = new HashSet<string>(StringComparer.Ordinal);

        void Visit(TopologyLayout layout)
        {
            if (!visited.Add(layout.Id)) return;
            if (!string.IsNullOrWhiteSpace(layout.ParentTopologyId) &&
                byId.TryGetValue(layout.ParentTopologyId, out var parent))
            {
                Visit(parent);
            }
            result.Add(layout);
        }

        foreach (var layout in layouts)
        {
            Visit(layout);
        }

        return result;
    }

    private static string ToSlug(string value)
    {
        var normalized = value.Trim().ToLowerInvariant();
        var cleaned = Regex.Replace(normalized, "[^a-z0-9_-]+", "-").Trim('-');
        if (cleaned.Length == 0) cleaned = "workspace";
        return cleaned.Length > 64 ? cleaned[..64] : cleaned;
    }
}
