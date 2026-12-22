using System.Text.Json;
using Broadcast.Api.Models;
using Broadcast.Api.Security;
using Broadcast.Contracts;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;
using Broadcast.Infrastructure.Profiles;
using Broadcast.Infrastructure.Runtime;

namespace Broadcast.Api.Endpoints;

public static class ConfigEndpoints
{
    public static IEndpointRouteBuilder MapConfigEndpoints(this IEndpointRouteBuilder app)
    {
        var config = app.MapGroup("/api/config");

        config.MapGet("/devices", GetConfigurationsAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        config.MapPost("/devices", CreateConfigurationAsync).RequireAuthorization(BroadcastPolicies.Admin);
        config.MapPut("/devices/{id}", UpdateConfigurationAsync).RequireAuthorization(BroadcastPolicies.Admin);
        config.MapDelete("/devices/{id}", DeleteConfigurationAsync).RequireAuthorization(BroadcastPolicies.Admin);

        config.MapGet("/profiles", GetProfiles).RequireAuthorization(BroadcastPolicies.Viewer);
        config.MapGet("/drivers", (IDeviceManager deviceManager) =>
            Results.Ok(deviceManager.GetSupportedDriverTypes())).RequireAuthorization(BroadcastPolicies.Viewer);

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
            BlueprintId: request.BlueprintId);

        try
        {
            var saved = await deviceManager.UpsertAndApplyAsync(configuration, cancellationToken).ConfigureAwait(false);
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
            BlueprintId: request.BlueprintId);

        try
        {
            var saved = await deviceManager.UpsertAndApplyAsync(configuration, cancellationToken).ConfigureAwait(false);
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

    private static async Task<IResult> DeleteConfigurationAsync(
        string id,
        IDeviceManager deviceManager,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var deleted = await deviceManager.DeleteAndStopAsync(id, cancellationToken).ConfigureAwait(false);
        if (deleted)
        {
            await AuditLogHelper.RecordAsync(
                    auditLogRepository, httpContext, timeProvider,
                    "CONFIG_DELETE", id, "Deleted device configuration",
                    succeeded: true, cancellationToken)
                .ConfigureAwait(false);
            return Results.NoContent();
        }

        return Results.NotFound(new { error = $"Device configuration '{id}' was not found." });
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
}
