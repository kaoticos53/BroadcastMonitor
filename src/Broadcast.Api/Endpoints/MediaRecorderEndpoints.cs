using Broadcast.Api.Models;
using Broadcast.Api.Security;
using Broadcast.Contracts;
using Broadcast.Contracts.Persistence;

namespace Broadcast.Api.Endpoints;

public static class MediaRecorderEndpoints
{
    public static IEndpointRouteBuilder MapMediaRecorderEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/devices/{deviceId}/recorder");

        group.MapGet("", GetStateAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        group.MapPost("/play", PlayAsync).RequireAuthorization(BroadcastPolicies.Operator);
        group.MapPost("/stop", StopAsync).RequireAuthorization(BroadcastPolicies.Operator);
        group.MapPost("/record", RecordAsync).RequireAuthorization(BroadcastPolicies.Operator);
        group.MapPost("/slot", SelectSlotAsync).RequireAuthorization(BroadcastPolicies.Operator);
        group.MapPost("/clip", SelectClipAsync).RequireAuthorization(BroadcastPolicies.Operator);

        return app;
    }

    private static async Task<IResult> GetStateAsync(
        string deviceId,
        IDeviceRegistry registry,
        IMonitoringStateStore stateStore,
        CancellationToken cancellationToken)
    {
        var (recorder, error) = ResolveRecorder(deviceId, registry);
        if (error is not null)
        {
            return error;
        }

        var state = await recorder!.GetRecorderStateAsync(cancellationToken).ConfigureAwait(false)
            ?? stateStore.GetMediaRecorderState(deviceId);
        return Results.Ok(state);
    }

    private static Task<IResult> PlayAsync(
        string deviceId,
        RecorderPlayRequest? request,
        IDeviceRegistry registry,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var speed = request?.Speed ?? 100;
        return ExecuteRecorderCommandAsync(
            deviceId,
            $"play speed={speed}",
            recorder => recorder.PlayAsync(speed, cancellationToken),
            registry,
            auditLogRepository,
            httpContext,
            timeProvider,
            cancellationToken);
    }

    private static Task<IResult> StopAsync(
        string deviceId,
        IDeviceRegistry registry,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken) =>
        ExecuteRecorderCommandAsync(
            deviceId,
            "stop",
            recorder => recorder.StopAsync(cancellationToken),
            registry,
            auditLogRepository,
            httpContext,
            timeProvider,
            cancellationToken);

    private static Task<IResult> RecordAsync(
        string deviceId,
        RecorderRecordRequest? request,
        IDeviceRegistry registry,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var clipName = string.IsNullOrWhiteSpace(request?.ClipName) ? null : request!.ClipName!.Trim();
        return ExecuteRecorderCommandAsync(
            deviceId,
            $"record name={clipName ?? "auto"}",
            recorder => recorder.RecordAsync(clipName, cancellationToken),
            registry,
            auditLogRepository,
            httpContext,
            timeProvider,
            cancellationToken);
    }

    private static Task<IResult> SelectSlotAsync(
        string deviceId,
        RecorderSlotRequest request,
        IDeviceRegistry registry,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (request.SlotId <= 0)
        {
            return Task.FromResult(Results.BadRequest(new { error = "SlotId must be greater than zero." }));
        }

        return ExecuteRecorderCommandAsync(
            deviceId,
            $"slot={request.SlotId}",
            recorder => recorder.SelectSlotAsync(request.SlotId, cancellationToken),
            registry,
            auditLogRepository,
            httpContext,
            timeProvider,
            cancellationToken);
    }

    private static Task<IResult> SelectClipAsync(
        string deviceId,
        RecorderClipRequest request,
        IDeviceRegistry registry,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (request.ClipId <= 0)
        {
            return Task.FromResult(Results.BadRequest(new { error = "ClipId must be greater than zero." }));
        }

        return ExecuteRecorderCommandAsync(
            deviceId,
            $"clip={request.ClipId}",
            recorder => recorder.SelectClipAsync(request.ClipId, cancellationToken),
            registry,
            auditLogRepository,
            httpContext,
            timeProvider,
            cancellationToken);
    }

    private static async Task<IResult> ExecuteRecorderCommandAsync(
        string deviceId,
        string details,
        Func<IMediaRecorderControl, Task> action,
        IDeviceRegistry registry,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var (recorder, error) = ResolveRecorder(deviceId, registry);
        if (error is not null)
        {
            return error;
        }

        try
        {
            await action(recorder!).ConfigureAwait(false);
            var updatedState = await recorder!.GetRecorderStateAsync(cancellationToken).ConfigureAwait(false);
            await AuditLogHelper.RecordAsync(
                    auditLogRepository, httpContext, timeProvider,
                    "RECORDER_CMD", deviceId, details,
                    succeeded: true, cancellationToken)
                .ConfigureAwait(false);
            return Results.Ok(updatedState);
        }
        catch (InvalidOperationException ex)
        {
            await AuditLogHelper.RecordAsync(
                    auditLogRepository, httpContext, timeProvider,
                    "RECORDER_CMD", deviceId, $"{details} error={ex.Message}",
                    succeeded: false, cancellationToken)
                .ConfigureAwait(false);
            return Results.BadRequest(new { error = ex.Message });
        }
        catch (ArgumentOutOfRangeException ex)
        {
            return Results.BadRequest(new { error = ex.Message });
        }
    }

    private static (IMediaRecorderControl? Recorder, IResult? Error) ResolveRecorder(string deviceId, IDeviceRegistry registry)
    {
        var driver = registry.GetDriver(deviceId);
        if (driver is null)
        {
            return (null, Results.NotFound(new { error = $"Device '{deviceId}' not found." }));
        }

        if (driver is not IMediaRecorderControl recorder)
        {
            return (null, Results.BadRequest(new { error = $"Device '{deviceId}' does not support MediaRecorderControl." }));
        }

        return (recorder, null);
    }
}
