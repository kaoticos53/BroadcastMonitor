using System.Text.Json;
using Broadcast.Api.Models;
using Broadcast.Api.Security;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;
using Broadcast.Infrastructure.Profiles;
using Broadcast.Infrastructure.Runtime;
using Broadcast.Protocols.Snmp;

namespace Broadcast.Api.Endpoints;

public static class ConfigEndpoints
{
    public static IEndpointRouteBuilder MapConfigEndpoints(this IEndpointRouteBuilder app)
    {
        var config = app.MapGroup("/api/config");

        config.MapGet("/devices", GetConfigurationsAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        config.MapPost("/devices", CreateConfigurationAsync).RequireAuthorization(BroadcastPolicies.Admin);
        config.MapPut("/devices/{id}", UpdateConfigurationAsync).RequireAuthorization(BroadcastPolicies.Admin);
        config.MapPost("/devices/switch-mode", SwitchPlantModeAsync).RequireAuthorization(BroadcastPolicies.Admin);
        config.MapPost("/devices/{id}/mode", SwitchDeviceModeAsync).RequireAuthorization(BroadcastPolicies.Admin);
        config.MapDelete("/devices/{id}", DeleteConfigurationAsync).RequireAuthorization(BroadcastPolicies.Admin);

        config.MapGet("/profiles", GetProfiles).RequireAuthorization(BroadcastPolicies.Viewer);
        config.MapPut("/profiles/{profileId}", SaveProfileAsync).RequireAuthorization(BroadcastPolicies.Admin);
        config.MapDelete("/profiles/{profileId}", DeleteProfileAsync).RequireAuthorization(BroadcastPolicies.Admin);
        config.MapPost("/mibs/parse", ParseMibsAsync).RequireAuthorization(BroadcastPolicies.Admin);
        config.MapGet("/mibs/library", ListMibLibraryAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        config.MapPost("/mibs/library", SaveMibLibraryAsync).RequireAuthorization(BroadcastPolicies.Admin);
        config.MapDelete("/mibs/library/{fileName}", DeleteMibLibraryAsync).RequireAuthorization(BroadcastPolicies.Admin);
        config.MapGet("/drivers", (IDeviceManager deviceManager) =>
            Results.Ok(deviceManager.GetSupportedDriverTypes())).RequireAuthorization(BroadcastPolicies.Viewer);
        config.MapGet("/drivers/metadata", GetDriverMetadata).RequireAuthorization(BroadcastPolicies.Viewer);

        return app;
    }

    private static async Task<IResult> GetConfigurationsAsync(
        IDeviceConfigurationRepository repository,
        CancellationToken cancellationToken)
    {
        var configs = await repository.GetAllAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        return Results.Ok(configs);
    }

    private static async Task<IResult> CreateConfigurationAsync(
        DeviceConfigurationRequest request,
        IDeviceManager deviceManager,
        IPortLabelRepository portLabelRepository,
        IEventBus eventBus,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Id))
        {
            return Results.BadRequest(new { error = "Id is required." });
        }

        var configuration = new DeviceConfiguration(
            Id: request.Id,
            Name: request.Name,
            DriverType: request.DriverType,
            Host: request.Host,
            Port: request.Port,
            Enabled: request.Enabled,
            ProfilePath: request.ProfilePath,
            SettingsJson: request.SettingsJson,
            BlueprintId: request.BlueprintId,
            Mode: request.Mode,
            SimulatedHost: request.SimulatedHost,
            SimulatedPort: request.SimulatedPort,
            SimulatorSettingsJson: request.SimulatorSettingsJson);

        try
        {
            var saved = await deviceManager.UpsertAndApplyAsync(configuration, cancellationToken).ConfigureAwait(false);
            await SyncSignalSourcePortLabelAsync(saved, portLabelRepository, eventBus, timeProvider, cancellationToken)
                .ConfigureAwait(false);
            await AuditLogHelper.RecordAsync(
                    auditLogRepository, httpContext, timeProvider,
                    "CONFIG_UPSERT", saved.Id, $"driver={saved.DriverType} endpoint={saved.Host}:{saved.Port} enabled={saved.Enabled}",
                    succeeded: true, cancellationToken)
                .ConfigureAwait(false);
            return Results.Created($"/api/config/devices/{saved.Id}", saved);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or FormatException or FileNotFoundException or JsonException)
        {
            return Results.BadRequest(new { error = ex.Message });
        }
    }

    private static async Task<IResult> UpdateConfigurationAsync(
        string id,
        DeviceConfigurationRequest request,
        IDeviceManager deviceManager,
        IPortLabelRepository portLabelRepository,
        IEventBus eventBus,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var configuration = new DeviceConfiguration(
            Id: id,
            Name: request.Name,
            DriverType: request.DriverType,
            Host: request.Host,
            Port: request.Port,
            Enabled: request.Enabled,
            ProfilePath: request.ProfilePath,
            SettingsJson: request.SettingsJson,
            BlueprintId: request.BlueprintId,
            Mode: request.Mode,
            SimulatedHost: request.SimulatedHost,
            SimulatedPort: request.SimulatedPort,
            SimulatorSettingsJson: request.SimulatorSettingsJson);

        try
        {
            var saved = await deviceManager.UpsertAndApplyAsync(configuration, cancellationToken).ConfigureAwait(false);
            await SyncSignalSourcePortLabelAsync(saved, portLabelRepository, eventBus, timeProvider, cancellationToken)
                .ConfigureAwait(false);
            await AuditLogHelper.RecordAsync(
                    auditLogRepository, httpContext, timeProvider,
                    "CONFIG_UPSERT", saved.Id, $"driver={saved.DriverType} endpoint={saved.Host}:{saved.Port} enabled={saved.Enabled}",
                    succeeded: true, cancellationToken)
                .ConfigureAwait(false);
            return Results.Ok(saved);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or FormatException or FileNotFoundException or JsonException)
        {
            return Results.BadRequest(new { error = ex.Message });
        }
    }

    private static async Task<IResult> SwitchDeviceModeAsync(
        string id,
        SwitchDeviceModeRequest request,
        IDeviceManager deviceManager,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        try
        {
            var updated = await deviceManager.SwitchModeAsync(id, request.Mode, cancellationToken).ConfigureAwait(false);
            if (updated is null)
            {
                return Results.NotFound(new { error = $"Device configuration '{id}' was not found." });
            }

            await AuditLogHelper.RecordAsync(
                    auditLogRepository, httpContext, timeProvider,
                    "CONFIG_MODE_SWITCH", updated.Id,
                    $"mode={updated.Mode} endpoint={(updated.Mode == DeviceOperationMode.Simulated ? $"{updated.SimulatedHost}:{updated.SimulatedPort}" : $"{updated.Host}:{updated.Port}")}",
                    succeeded: true, cancellationToken)
                .ConfigureAwait(false);

            return Results.Ok(updated);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or FormatException)
        {
            return Results.BadRequest(new { error = ex.Message });
        }
    }

    private static async Task<IResult> SwitchPlantModeAsync(
        SwitchPlantModeRequest request,
        IDeviceConfigurationRepository repository,
        IDeviceManager deviceManager,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var allConfigs = await repository.GetAllAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        var filterIds = request.DeviceIds is { Count: > 0 }
            ? new HashSet<string>(request.DeviceIds, StringComparer.OrdinalIgnoreCase)
            : null;

        var selectedConfigs = filterIds is null
            ? allConfigs
            : allConfigs.Where(c => filterIds.Contains(c.Id)).ToArray();

        var workingConfigs = allConfigs.ToList();
        var items = new List<PlantModeChangeItemDto>(selectedConfigs.Count);
        var appliedCount = 0;
        var skippedCount = 0;

        foreach (var cfg in selectedConfigs)
        {
            if (!SimulatedEndpointAllocator.SupportsProtocolSimulation(cfg.DriverType))
            {
                skippedCount++;
                items.Add(new PlantModeChangeItemDto(
                    cfg.Id,
                    cfg.Name,
                    cfg.DriverType,
                    cfg.Mode,
                    cfg.Mode,
                    TargetEndpoint: null,
                    Applied: false,
                    SkippedReason: "Driver does not support protocol simulation"));
                continue;
            }

            if (request.TargetMode == DeviceOperationMode.Real && string.IsNullOrWhiteSpace(cfg.Host))
            {
                skippedCount++;
                items.Add(new PlantModeChangeItemDto(
                    cfg.Id,
                    cfg.Name,
                    cfg.DriverType,
                    cfg.Mode,
                    cfg.Mode,
                    TargetEndpoint: null,
                    Applied: false,
                    SkippedReason: "Real Host is not configured"));
                continue;
            }

            string targetEndpoint;
            if (request.TargetMode == DeviceOperationMode.Real)
            {
                targetEndpoint = $"{cfg.Host}:{cfg.Port}";
            }
            else
            {
                var (simHost, simPort) = SimulatedEndpointAllocator.ResolveEndpoint(cfg, workingConfigs);
                targetEndpoint = $"{simHost}:{simPort}";

                var idx = workingConfigs.FindIndex(c => string.Equals(c.Id, cfg.Id, StringComparison.OrdinalIgnoreCase));
                var updatedPreview = cfg with { SimulatedHost = simHost, SimulatedPort = simPort, Mode = DeviceOperationMode.Simulated };
                if (idx >= 0)
                {
                    workingConfigs[idx] = updatedPreview;
                }
                else
                {
                    workingConfigs.Add(updatedPreview);
                }
            }

            if (request.DryRun)
            {
                items.Add(new PlantModeChangeItemDto(
                    cfg.Id,
                    cfg.Name,
                    cfg.DriverType,
                    cfg.Mode,
                    request.TargetMode,
                    targetEndpoint,
                    Applied: false,
                    SkippedReason: cfg.Mode == request.TargetMode ? "Already in target mode" : null));
                continue;
            }

            if (cfg.Mode == request.TargetMode)
            {
                skippedCount++;
                items.Add(new PlantModeChangeItemDto(
                    cfg.Id,
                    cfg.Name,
                    cfg.DriverType,
                    cfg.Mode,
                    cfg.Mode,
                    targetEndpoint,
                    Applied: false,
                    SkippedReason: "Already in target mode"));
                continue;
            }

            try
            {
                var updated = await deviceManager.SwitchModeAsync(cfg.Id, request.TargetMode, cancellationToken)
                    .ConfigureAwait(false);
                if (updated is null)
                {
                    skippedCount++;
                    items.Add(new PlantModeChangeItemDto(
                        cfg.Id,
                        cfg.Name,
                        cfg.DriverType,
                        cfg.Mode,
                        cfg.Mode,
                        TargetEndpoint: null,
                        Applied: false,
                        SkippedReason: "Device configuration not found"));
                    continue;
                }

                var resolvedEndpoint = updated.Mode == DeviceOperationMode.Simulated
                    ? $"{updated.SimulatedHost}:{updated.SimulatedPort}"
                    : $"{updated.Host}:{updated.Port}";

                appliedCount++;
                items.Add(new PlantModeChangeItemDto(
                    updated.Id,
                    updated.Name,
                    updated.DriverType,
                    cfg.Mode,
                    updated.Mode,
                    resolvedEndpoint,
                    Applied: true));
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or InvalidOperationException)
            {
                skippedCount++;
                items.Add(new PlantModeChangeItemDto(
                    cfg.Id,
                    cfg.Name,
                    cfg.DriverType,
                    cfg.Mode,
                    cfg.Mode,
                    TargetEndpoint: null,
                    Applied: false,
                    SkippedReason: ex.Message));
            }
        }

        if (!request.DryRun)
        {
            await AuditLogHelper.RecordAsync(
                    auditLogRepository,
                    httpContext,
                    timeProvider,
                    "PLANT_MODE_SWITCH",
                    "plant",
                    $"target={request.TargetMode} applied={appliedCount} skipped={skippedCount}",
                    succeeded: true,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        return Results.Ok(new SwitchPlantModeResultDto(request.DryRun, request.TargetMode, items));
    }

    private static IResult GetDriverMetadata(IDeviceManager deviceManager)
    {
        var metadata = deviceManager.GetSupportedDriverTypes()
            .OrderBy(d => d, StringComparer.OrdinalIgnoreCase)
            .Select(ClassifyDriver)
            .ToArray();
        return Results.Ok(metadata);
    }

    private static DriverMetadataDto ClassifyDriver(string driverType)
    {
        if (SimulatedEndpointAllocator.SupportsProtocolSimulation(driverType))
        {
            return new DriverMetadataDto(driverType, "Protocol", SupportsProtocolSimulation: true, IsLegacyFake: false);
        }

        if (driverType.Equals("SimulatedSwitcher", StringComparison.OrdinalIgnoreCase) ||
            driverType.Equals("SimulatedSignalSource", StringComparison.OrdinalIgnoreCase))
        {
            return new DriverMetadataDto(driverType, "DiagramUtility", SupportsProtocolSimulation: false, IsLegacyFake: false);
        }

        if (driverType.Equals("SimulatedRouter", StringComparison.OrdinalIgnoreCase) ||
            driverType.Equals("SimulatedVideohub", StringComparison.OrdinalIgnoreCase) ||
            driverType.Equals("SimulatedTelemetry", StringComparison.OrdinalIgnoreCase))
        {
            return new DriverMetadataDto(driverType, "LegacyFake", SupportsProtocolSimulation: false, IsLegacyFake: true);
        }

        return new DriverMetadataDto(driverType, "Other", SupportsProtocolSimulation: false, IsLegacyFake: false);
    }

    private static async Task<IResult> DeleteConfigurationAsync(
        string id,
        IDeviceManager deviceManager,
        IPortLabelRepository portLabelRepository,
        IEventBus eventBus,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var deleted = await deviceManager.DeleteAndStopAsync(id, cancellationToken).ConfigureAwait(false);
        if (deleted)
        {
            var staleLabels = await portLabelRepository.GetByDeviceAsync(id, cancellationToken).ConfigureAwait(false);
            foreach (var label in staleLabels)
            {
                await portLabelRepository
                    .DeleteAsync(id, label.Direction, label.Level, label.PortIndex, cancellationToken)
                    .ConfigureAwait(false);
            }
            if (staleLabels.Count > 0)
            {
                await eventBus
                    .PublishAsync(new PortLabelChangedEvent(id, Config: null, timeProvider.GetUtcNow()), cancellationToken)
                    .ConfigureAwait(false);
            }

            await AuditLogHelper.RecordAsync(
                    auditLogRepository, httpContext, timeProvider,
                    "CONFIG_DELETE", id, "Deleted device configuration",
                    succeeded: true, cancellationToken)
                .ConfigureAwait(false);
            return Results.NoContent();
        }

        return Results.NotFound(new { error = $"Device configuration '{id}' was not found." });
    }

    private static async Task SyncSignalSourcePortLabelAsync(
        DeviceConfiguration saved,
        IPortLabelRepository portLabelRepository,
        IEventBus eventBus,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!string.Equals(saved.DriverType, "SimulatedSignalSource", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var signalName = ExtractSignalName(saved);
        if (string.IsNullOrWhiteSpace(signalName))
        {
            return;
        }

        var now = timeProvider.GetUtcNow();
        var config = new PortLabelConfig(
            DeviceId: saved.Id,
            Direction: RouterPortDirection.Output,
            Level: "Video",
            PortIndex: 0,
            FixedLabel: signalName,
            Mode: PortLabelMode.Fixed,
            UpdatedAt: now);

        await portLabelRepository.UpsertAsync(config, cancellationToken).ConfigureAwait(false);
        await eventBus.PublishAsync(new PortLabelChangedEvent(saved.Id, config, now), cancellationToken).ConfigureAwait(false);
    }

    private static string ExtractSignalName(DeviceConfiguration config)
    {
        if (!string.IsNullOrWhiteSpace(config.SettingsJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(config.SettingsJson);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    foreach (var prop in doc.RootElement.EnumerateObject())
                    {
                        if (string.Equals(prop.Name, "signalName", StringComparison.OrdinalIgnoreCase) &&
                            prop.Value.ValueKind == JsonValueKind.String)
                        {
                            var value = prop.Value.GetString()?.Trim();
                            if (!string.IsNullOrWhiteSpace(value))
                            {
                                return value;
                            }
                        }
                    }
                }
            }
            catch (JsonException)
            {
                // Fall back to device display name if SettingsJson is invalid.
            }
        }

        return config.Name.Trim();
    }

    private static IResult GetProfiles(
        DriverFactoryOptions options,
        SnmpProfileLoader profileLoader)
    {
        if (!Directory.Exists(options.ProfilesDirectory))
        {
            return Results.Ok(Array.Empty<SnmpProfileSummaryDto>());
        }

        var summaries = new List<SnmpProfileSummaryDto>();
        foreach (var filePath in Directory.EnumerateFiles(options.ProfilesDirectory, "*.json", SearchOption.TopDirectoryOnly)
                     .OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
        {
            var profile = profileLoader.LoadFromFile(filePath);
            summaries.Add(new SnmpProfileSummaryDto(
                FileName: Path.GetFileName(filePath),
                ProfileId: profile.ProfileId,
                Name: profile.Name,
                DeviceType: profile.DeviceType,
                Version: profile.EffectiveVersion,
                PollIntervalSeconds: Math.Max(1, (int)Math.Ceiling(profile.EffectivePollInterval.TotalSeconds))));
        }

        return Results.Ok(summaries);
    }

    private static async Task<IResult> ParseMibsAsync(
        ParseMibsRequest request,
        MibLibraryStore mibLibrary,
        CancellationToken cancellationToken)
    {
        if (request.Files is null || request.Files.Count == 0)
        {
            return Results.BadRequest(new { error = "At least one MIB file is required." });
        }

        var uploadedContents = request.Files.Select(f => f.Content ?? string.Empty).ToArray();
        var baseMibs = await mibLibrary.LoadRequiredContentsAsync(uploadedContents, cancellationToken)
            .ConfigureAwait(false);
        var uploadedNames = new HashSet<string>(
            request.Files.Select(f => Path.GetFileName(f.FileName ?? string.Empty)),
            StringComparer.OrdinalIgnoreCase);

        var combined = new List<string>(baseMibs.Count + uploadedContents.Length);
        foreach (var (name, content) in baseMibs)
        {
            if (!uploadedNames.Contains(name))
            {
                combined.Add(content);
            }
        }
        combined.AddRange(uploadedContents);

        var result = MibParser.ParseMany(combined);
        return Results.Ok(result);
    }

    private static async Task<IResult> ListMibLibraryAsync(
        MibLibraryStore mibLibrary,
        CancellationToken cancellationToken)
    {
        var entries = await mibLibrary.ListAsync(cancellationToken).ConfigureAwait(false);
        return Results.Ok(entries);
    }

    private static async Task<IResult> SaveMibLibraryAsync(
        ParseMibsRequest request,
        MibLibraryStore mibLibrary,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (request.Files is null || request.Files.Count == 0)
        {
            return Results.BadRequest(new { error = "At least one MIB file is required." });
        }

        var saved = new List<MibLibraryEntry>(request.Files.Count);
        try
        {
            foreach (var f in request.Files)
            {
                saved.Add(await mibLibrary.SaveAsync(f.FileName, f.Content, cancellationToken).ConfigureAwait(false));
            }
        }
        catch (InvalidDataException ex)
        {
            return Results.BadRequest(new { error = ex.Message });
        }

        await AuditLogHelper.RecordAsync(
                auditLogRepository,
                httpContext,
                timeProvider,
                "MIB_LIBRARY_SAVE",
                string.Join(",", saved.Select(s => s.FileName)),
                $"Saved {saved.Count} base MIB file(s) to library",
                succeeded: true,
                cancellationToken)
            .ConfigureAwait(false);

        return Results.Ok(saved);
    }

    private static async Task<IResult> DeleteMibLibraryAsync(
        string fileName,
        MibLibraryStore mibLibrary,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var deleted = await mibLibrary.DeleteAsync(fileName, cancellationToken).ConfigureAwait(false);
        if (!deleted)
        {
            return Results.NotFound(new { error = $"MIB '{fileName}' was not found." });
        }

        await AuditLogHelper.RecordAsync(
                auditLogRepository,
                httpContext,
                timeProvider,
                "MIB_LIBRARY_DELETE",
                fileName,
                $"Deleted base MIB '{fileName}'",
                succeeded: true,
                cancellationToken)
            .ConfigureAwait(false);

        return Results.NoContent();
    }

    private static async Task<IResult> SaveProfileAsync(
        string profileId,
        SnmpProfile profile,
        DriverFactoryOptions options,
        SnmpProfileLoader profileLoader,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var normalized = profile with { ProfileId = profileId };
        try
        {
            var saved = await profileLoader.SaveProfileAsync(options.ProfilesDirectory, normalized, cancellationToken)
                .ConfigureAwait(false);
            await AuditLogHelper.RecordAsync(
                    auditLogRepository,
                    httpContext,
                    timeProvider,
                    "SNMP_PROFILE_SAVE",
                    profileId,
                    $"Saved SNMP profile '{saved.Name}' ({saved.Metrics?.Count ?? 0} metrics)",
                    succeeded: true,
                    cancellationToken)
                .ConfigureAwait(false);
            return Results.Ok(saved);
        }
        catch (InvalidDataException ex)
        {
            return Results.BadRequest(new { error = ex.Message });
        }
    }

    private static async Task<IResult> DeleteProfileAsync(
        string profileId,
        DriverFactoryOptions options,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(profileId) ||
            !System.Text.RegularExpressions.Regex.IsMatch(profileId, "^[a-zA-Z0-9_-]{1,64}$"))
        {
            return Results.BadRequest(new { error = "Invalid profileId." });
        }

        var root = Path.GetFullPath(options.ProfilesDirectory);
        if (!root.EndsWith(Path.DirectorySeparatorChar)) root += Path.DirectorySeparatorChar;
        var path = Path.GetFullPath(Path.Combine(root, $"{profileId}.json"));
        if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
        {
            return Results.NotFound(new { error = $"SNMP profile '{profileId}' not found." });
        }

        File.Delete(path);
        await AuditLogHelper.RecordAsync(
                auditLogRepository,
                httpContext,
                timeProvider,
                "SNMP_PROFILE_DELETE",
                profileId,
                $"Deleted SNMP profile '{profileId}'",
                succeeded: true,
                cancellationToken)
            .ConfigureAwait(false);
        return Results.NoContent();
    }
}
