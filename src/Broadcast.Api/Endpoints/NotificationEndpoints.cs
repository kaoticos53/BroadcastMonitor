using Broadcast.Api.Models;
using Broadcast.Api.Security;
using Broadcast.Contracts;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;

namespace Broadcast.Api.Endpoints;

public static class NotificationEndpoints
{
    public static IEndpointRouteBuilder MapNotificationEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/notifications/channels")
            .RequireAuthorization(BroadcastPolicies.Admin);

        group.MapGet("", ListAsync);
        group.MapPost("", CreateAsync);
        group.MapPut("/{id}", UpdateAsync);
        group.MapDelete("/{id}", DeleteAsync);
        group.MapPost("/{id}/test", TestAsync);

        return app;
    }

    private static async Task<IResult> ListAsync(
        INotificationChannelRepository repository,
        CancellationToken cancellationToken)
    {
        var channels = await repository.GetAllAsync(cancellationToken).ConfigureAwait(false);
        return Results.Ok(channels.Select(ToDto).ToArray());
    }

    private static async Task<IResult> CreateAsync(
        UpsertNotificationChannelRequest request,
        INotificationChannelRepository repository,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var validationError = ValidateRequest(request, requireTarget: true);
        if (validationError is not null)
        {
            return Results.BadRequest(new { error = validationError });
        }

        var id = string.IsNullOrWhiteSpace(request.Id) ? Guid.NewGuid().ToString("N")[..12] : request.Id.Trim();
        var channel = new NotificationChannelConfig(
            Id: id,
            Name: request.Name.Trim(),
            Kind: request.Kind,
            TargetUrlOrHost: request.TargetUrlOrHost!.Trim(),
            Port: request.Kind == NotificationChannelKind.SyslogUdp ? (request.Port ?? 514) : null,
            MinSeverity: request.MinSeverity,
            SuppressDownstream: request.SuppressDownstream,
            CooldownSeconds: request.CooldownSeconds,
            Enabled: request.Enabled,
            UpdatedAt: timeProvider.GetUtcNow());

        await repository.UpsertAsync(channel, cancellationToken).ConfigureAwait(false);
        await AuditLogHelper.RecordAsync(
                auditLogRepository, httpContext, timeProvider,
                "NOTIFICATION_CHANNEL_CREATE", id, $"kind={channel.Kind} name={channel.Name}",
                succeeded: true, cancellationToken)
            .ConfigureAwait(false);

        return Results.Created($"/api/notifications/channels/{id}", ToDto(channel));
    }

    private static async Task<IResult> UpdateAsync(
        string id,
        UpsertNotificationChannelRequest request,
        INotificationChannelRepository repository,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var existing = await repository.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        if (existing is null)
        {
            return Results.NotFound(new { error = $"Notification channel '{id}' not found." });
        }

        var preserveTarget = NotificationSecretMasker.IsMaskedPlaceholder(request.TargetUrlOrHost);
        var validationError = ValidateRequest(request, requireTarget: !preserveTarget);
        if (validationError is not null)
        {
            return Results.BadRequest(new { error = validationError });
        }

        var target = preserveTarget ? existing.TargetUrlOrHost : request.TargetUrlOrHost!.Trim();
        var updated = existing with
        {
            Name = request.Name.Trim(),
            Kind = request.Kind,
            TargetUrlOrHost = target,
            Port = request.Kind == NotificationChannelKind.SyslogUdp ? (request.Port ?? existing.Port ?? 514) : null,
            MinSeverity = request.MinSeverity,
            SuppressDownstream = request.SuppressDownstream,
            CooldownSeconds = request.CooldownSeconds,
            Enabled = request.Enabled,
            UpdatedAt = timeProvider.GetUtcNow()
        };

        await repository.UpsertAsync(updated, cancellationToken).ConfigureAwait(false);
        await AuditLogHelper.RecordAsync(
                auditLogRepository, httpContext, timeProvider,
                "NOTIFICATION_CHANNEL_UPDATE", id, $"kind={updated.Kind} name={updated.Name} preservedTarget={preserveTarget}",
                succeeded: true, cancellationToken)
            .ConfigureAwait(false);

        return Results.Ok(ToDto(updated));
    }

    private static async Task<IResult> DeleteAsync(
        string id,
        INotificationChannelRepository repository,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var deleted = await repository.DeleteAsync(id, cancellationToken).ConfigureAwait(false);
        if (!deleted)
        {
            return Results.NotFound(new { error = $"Notification channel '{id}' not found." });
        }

        await AuditLogHelper.RecordAsync(
                auditLogRepository, httpContext, timeProvider,
                "NOTIFICATION_CHANNEL_DELETE", id, null,
                succeeded: true, cancellationToken)
            .ConfigureAwait(false);

        return Results.NoContent();
    }

    private static async Task<IResult> TestAsync(
        string id,
        INotificationDispatcher dispatcher,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await dispatcher.SendTestAsync(id, cancellationToken).ConfigureAwait(false);
            await AuditLogHelper.RecordAsync(
                    auditLogRepository, httpContext, timeProvider,
                    "NOTIFICATION_CHANNEL_TEST", id, result.Message,
                    succeeded: result.Succeeded, cancellationToken)
                .ConfigureAwait(false);
            return Results.Ok(result);
        }
        catch (KeyNotFoundException ex)
        {
            return Results.NotFound(new { error = ex.Message });
        }
    }

    private static string? ValidateRequest(UpsertNotificationChannelRequest request, bool requireTarget)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return "Channel Name is required.";
        }

        if (request.CooldownSeconds < 0)
        {
            return "CooldownSeconds must be zero or greater.";
        }

        if (request.Kind == NotificationChannelKind.SyslogUdp && request.Port is < 1 or > 65535)
        {
            return "Syslog UDP port must be between 1 and 65535.";
        }

        if (requireTarget)
        {
            if (string.IsNullOrWhiteSpace(request.TargetUrlOrHost))
            {
                return "TargetUrlOrHost is required.";
            }

            if (request.Kind != NotificationChannelKind.SyslogUdp)
            {
                if (!Uri.TryCreate(request.TargetUrlOrHost.Trim(), UriKind.Absolute, out var uri) ||
                    (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                {
                    return "Webhook target must be a valid http or https URL.";
                }
            }
        }

        return null;
    }

    private static NotificationChannelDto ToDto(NotificationChannelConfig c) =>
        new(
            Id: c.Id,
            Name: c.Name,
            Kind: c.Kind,
            MaskedTarget: NotificationSecretMasker.MaskTarget(c.Kind, c.TargetUrlOrHost),
            Port: c.Port,
            MinSeverity: c.MinSeverity,
            SuppressDownstream: c.SuppressDownstream,
            CooldownSeconds: c.CooldownSeconds,
            Enabled: c.Enabled,
            UpdatedAt: c.UpdatedAt);
}
