using Broadcast.Api.Models;
using Broadcast.Api.Security;
using Broadcast.Contracts;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;

namespace Broadcast.Api.Endpoints;

public static class AutomationEndpoints
{
    public static IEndpointRouteBuilder MapAutomationEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/automation");

        group.MapGet("/rules", GetRulesAsync).RequireAuthorization(BroadcastPolicies.Viewer);
        group.MapPost("/rules", CreateRuleAsync).RequireAuthorization(BroadcastPolicies.Admin);
        group.MapPut("/rules/{ruleId}", UpdateRuleAsync).RequireAuthorization(BroadcastPolicies.Admin);
        group.MapDelete("/rules/{ruleId}", DeleteRuleAsync).RequireAuthorization(BroadcastPolicies.Admin);
        group.MapPost("/rules/{ruleId}/test", TestRuleAsync).RequireAuthorization(BroadcastPolicies.Admin);
        group.MapGet("/executions", GetExecutionsAsync).RequireAuthorization(BroadcastPolicies.Viewer);

        return app;
    }

    private static async Task<IResult> GetRulesAsync(
        IAutomationRuleRepository repository,
        CancellationToken cancellationToken)
    {
        var rules = await repository.GetAllAsync(cancellationToken).ConfigureAwait(false);
        return Results.Ok(rules);
    }

    private static async Task<IResult> CreateRuleAsync(
        UpsertAutomationRuleRequest request,
        IAutomationRuleRepository repository,
        IAutomationEngine engine,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var id = string.IsNullOrWhiteSpace(request.Id) ? $"rule-{Guid.NewGuid():N}" : request.Id.Trim();
        var error = ValidateRuleRequest(request);
        if (error is not null)
        {
            return Results.BadRequest(new { error });
        }

        var rule = ToDomain(id, request, timeProvider.GetUtcNow());
        var saved = await repository.UpsertAsync(rule, cancellationToken).ConfigureAwait(false);
        engine.NotifyRulesChanged();

        await AuditLogHelper.RecordAsync(
                auditLogRepository, httpContext, timeProvider,
                "AUTOMATION_RULE_UPSERT", saved.Id,
                $"name={saved.Name} trigger={saved.TriggerKind} enabled={saved.Enabled}",
                succeeded: true, cancellationToken)
            .ConfigureAwait(false);

        return Results.Created($"/api/automation/rules/{saved.Id}", saved);
    }

    private static async Task<IResult> UpdateRuleAsync(
        string ruleId,
        UpsertAutomationRuleRequest request,
        IAutomationRuleRepository repository,
        IAutomationEngine engine,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(ruleId))
        {
            return Results.BadRequest(new { error = "Rule id is required." });
        }

        var error = ValidateRuleRequest(request);
        if (error is not null)
        {
            return Results.BadRequest(new { error });
        }

        var rule = ToDomain(ruleId.Trim(), request, timeProvider.GetUtcNow());
        var saved = await repository.UpsertAsync(rule, cancellationToken).ConfigureAwait(false);
        engine.NotifyRulesChanged();

        await AuditLogHelper.RecordAsync(
                auditLogRepository, httpContext, timeProvider,
                "AUTOMATION_RULE_UPSERT", saved.Id,
                $"name={saved.Name} trigger={saved.TriggerKind} enabled={saved.Enabled}",
                succeeded: true, cancellationToken)
            .ConfigureAwait(false);

        return Results.Ok(saved);
    }

    private static async Task<IResult> DeleteRuleAsync(
        string ruleId,
        IAutomationRuleRepository repository,
        IAutomationEngine engine,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var deleted = await repository.DeleteAsync(ruleId, cancellationToken).ConfigureAwait(false);
        if (!deleted)
        {
            return Results.NotFound(new { error = $"Automation rule '{ruleId}' was not found." });
        }

        engine.NotifyRulesChanged();
        await AuditLogHelper.RecordAsync(
                auditLogRepository, httpContext, timeProvider,
                "AUTOMATION_RULE_DELETE", ruleId, "Deleted automation rule",
                succeeded: true, cancellationToken)
            .ConfigureAwait(false);

        return Results.NoContent();
    }

    private static async Task<IResult> TestRuleAsync(
        string ruleId,
        TestAutomationRuleRequest? request,
        IAutomationRuleRepository repository,
        IAutomationEngine engine,
        IAuditLogRepository auditLogRepository,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var rule = await repository.GetByIdAsync(ruleId, cancellationToken).ConfigureAwait(false);
        if (rule is null)
        {
            return Results.NotFound(new { error = $"Automation rule '{ruleId}' was not found." });
        }

        var dryRun = request?.DryRun ?? true;
        var result = await engine.ExecuteRuleAsync(
                rule,
                dryRun ? "ManualDryRun" : "ManualTestRun",
                dryRun,
                cancellationToken)
            .ConfigureAwait(false);

        await AuditLogHelper.RecordAsync(
                auditLogRepository, httpContext, timeProvider,
                "AUTOMATION_RULE_TEST", rule.Id,
                $"dryRun={dryRun} ok={result.AllSucceeded}",
                succeeded: result.AllSucceeded, cancellationToken)
            .ConfigureAwait(false);

        return Results.Ok(result);
    }

    private static async Task<IResult> GetExecutionsAsync(
        string? ruleId,
        int? limit,
        IAutomationRuleRepository repository,
        CancellationToken cancellationToken)
    {
        var effectiveLimit = limit ?? 100;
        if (effectiveLimit <= 0)
        {
            return Results.BadRequest(new { error = "'limit' must be greater than zero." });
        }

        var items = await repository
            .QueryExecutionsAsync(ruleId, Math.Min(effectiveLimit, 1000), cancellationToken)
            .ConfigureAwait(false);

        return Results.Ok(items);
    }

    private static string? ValidateRuleRequest(UpsertAutomationRuleRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return "Rule Name is required.";
        }

        if (string.IsNullOrWhiteSpace(request.SourceDeviceId))
        {
            return "SourceDeviceId is required.";
        }

        if (request.HoldOffSeconds < 0 || request.CooldownSeconds < 0)
        {
            return "HoldOffSeconds and CooldownSeconds must be zero or greater.";
        }

        if (request.Actions is null || request.Actions.Count == 0)
        {
            return "Rule must contain at least one action.";
        }

        if (request.TriggerKind == AutomationTriggerKind.ParameterThreshold &&
            (string.IsNullOrWhiteSpace(request.ParameterId) || !request.ComparisonOperator.HasValue || !request.ThresholdValue.HasValue))
        {
            return "ParameterThreshold trigger requires ParameterId, ComparisonOperator, and ThresholdValue.";
        }

        return null;
    }

    private static AutomationRule ToDomain(string id, UpsertAutomationRuleRequest req, DateTimeOffset now) =>
        new(
            Id: id,
            Name: req.Name.Trim(),
            Enabled: req.Enabled,
            SourceDeviceId: req.SourceDeviceId.Trim(),
            TriggerKind: req.TriggerKind,
            AlarmCode: string.IsNullOrWhiteSpace(req.AlarmCode) ? null : req.AlarmCode.Trim(),
            ParameterId: string.IsNullOrWhiteSpace(req.ParameterId) ? null : req.ParameterId.Trim(),
            ComparisonOperator: req.ComparisonOperator,
            ThresholdValue: req.ThresholdValue,
            PortIndex: req.PortIndex,
            HoldOffSeconds: req.HoldOffSeconds,
            CooldownSeconds: req.CooldownSeconds,
            Actions: req.Actions,
            UpdatedAt: now);
}
