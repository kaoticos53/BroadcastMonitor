using System.Text.Json;
using System.Text.Json.Serialization;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;
using Microsoft.EntityFrameworkCore;

namespace Broadcast.Infrastructure.Persistence;

public sealed class SqliteAutomationRuleRepository(
    AppDbContext dbContext,
    TimeProvider? timeProvider = null) : IAutomationRuleRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public async Task<IReadOnlyList<AutomationRule>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var entities = await dbContext.AutomationRules
            .AsNoTracking()
            .OrderBy(r => r.Name)
            .ThenBy(r => r.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return entities.Select(ToDomain).ToArray();
    }

    public async Task<AutomationRule?> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        var entity = await dbContext.AutomationRules
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == id, cancellationToken)
            .ConfigureAwait(false);

        return entity is null ? null : ToDomain(entity);
    }

    public async Task<AutomationRule> UpsertAsync(AutomationRule rule, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentException.ThrowIfNullOrWhiteSpace(rule.Id);
        ArgumentException.ThrowIfNullOrWhiteSpace(rule.Name);
        ArgumentException.ThrowIfNullOrWhiteSpace(rule.SourceDeviceId);

        var now = rule.UpdatedAt ?? _timeProvider.GetUtcNow();
        var actionsJson = JsonSerializer.Serialize(rule.Actions ?? Array.Empty<AutomationActionSpec>(), JsonOptions);

        var existing = await dbContext.AutomationRules
            .FirstOrDefaultAsync(r => r.Id == rule.Id, cancellationToken)
            .ConfigureAwait(false);

        if (existing is null)
        {
            existing = new AutomationRuleEntity
            {
                Id = rule.Id,
                Name = rule.Name,
                Enabled = rule.Enabled,
                SourceDeviceId = rule.SourceDeviceId,
                TriggerKind = (int)rule.TriggerKind,
                AlarmCode = rule.AlarmCode,
                ParameterId = rule.ParameterId,
                ComparisonOperator = rule.ComparisonOperator.HasValue ? (int)rule.ComparisonOperator.Value : null,
                ThresholdValue = rule.ThresholdValue,
                PortIndex = rule.PortIndex,
                HoldOffSeconds = Math.Max(0, rule.HoldOffSeconds),
                CooldownSeconds = Math.Max(0, rule.CooldownSeconds),
                ActionsJson = actionsJson,
                UpdatedAt = now
            };
            await dbContext.AutomationRules.AddAsync(existing, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            existing.Name = rule.Name;
            existing.Enabled = rule.Enabled;
            existing.SourceDeviceId = rule.SourceDeviceId;
            existing.TriggerKind = (int)rule.TriggerKind;
            existing.AlarmCode = rule.AlarmCode;
            existing.ParameterId = rule.ParameterId;
            existing.ComparisonOperator = rule.ComparisonOperator.HasValue ? (int)rule.ComparisonOperator.Value : null;
            existing.ThresholdValue = rule.ThresholdValue;
            existing.PortIndex = rule.PortIndex;
            existing.HoldOffSeconds = Math.Max(0, rule.HoldOffSeconds);
            existing.CooldownSeconds = Math.Max(0, rule.CooldownSeconds);
            existing.ActionsJson = actionsJson;
            existing.UpdatedAt = now;
        }

        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return ToDomain(existing);
    }

    public async Task<bool> DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        var existing = await dbContext.AutomationRules
            .FirstOrDefaultAsync(r => r.Id == id, cancellationToken)
            .ConfigureAwait(false);

        if (existing is null)
        {
            return false;
        }

        dbContext.AutomationRules.Remove(existing);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    public async Task<AutomationExecutionRecord> AppendExecutionAsync(
        AutomationExecutionRecord record,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);

        var entity = new AutomationExecutionEntity
        {
            RuleId = record.RuleId,
            RuleName = record.RuleName,
            SourceDeviceId = record.SourceDeviceId,
            TriggerSummary = record.TriggerSummary,
            DryRun = record.DryRun,
            AllSucceeded = record.AllSucceeded,
            ActionResultsJson = JsonSerializer.Serialize(record.ActionResults ?? Array.Empty<AutomationActionResult>(), JsonOptions),
            ExecutedAt = record.ExecutedAt == default ? _timeProvider.GetUtcNow() : record.ExecutedAt
        };

        await dbContext.AutomationExecutions.AddAsync(entity, cancellationToken).ConfigureAwait(false);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return ToExecutionDomain(entity);
    }

    public async Task<IReadOnlyList<AutomationExecutionRecord>> QueryExecutionsAsync(
        string? ruleId = null,
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        var query = dbContext.AutomationExecutions.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(ruleId))
        {
            query = query.Where(e => e.RuleId == ruleId);
        }

        var entities = await query
            .OrderByDescending(e => e.ExecutedAt)
            .ThenByDescending(e => e.Id)
            .Take(Math.Clamp(limit, 1, 1000))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return entities.Select(ToExecutionDomain).ToArray();
    }

    private static AutomationRule ToDomain(AutomationRuleEntity entity)
    {
        var actions = JsonSerializer.Deserialize<List<AutomationActionSpec>>(entity.ActionsJson, JsonOptions) ?? [];
        return new AutomationRule(
            Id: entity.Id,
            Name: entity.Name,
            Enabled: entity.Enabled,
            SourceDeviceId: entity.SourceDeviceId,
            TriggerKind: (AutomationTriggerKind)entity.TriggerKind,
            AlarmCode: entity.AlarmCode,
            ParameterId: entity.ParameterId,
            ComparisonOperator: entity.ComparisonOperator.HasValue ? (AutomationComparisonOperator)entity.ComparisonOperator.Value : null,
            ThresholdValue: entity.ThresholdValue,
            PortIndex: entity.PortIndex,
            HoldOffSeconds: entity.HoldOffSeconds,
            CooldownSeconds: entity.CooldownSeconds,
            Actions: actions,
            UpdatedAt: entity.UpdatedAt);
    }

    private static AutomationExecutionRecord ToExecutionDomain(AutomationExecutionEntity entity)
    {
        var results = JsonSerializer.Deserialize<List<AutomationActionResult>>(entity.ActionResultsJson, JsonOptions) ?? [];
        return new AutomationExecutionRecord(
            Id: entity.Id,
            RuleId: entity.RuleId,
            RuleName: entity.RuleName,
            SourceDeviceId: entity.SourceDeviceId,
            TriggerSummary: entity.TriggerSummary,
            DryRun: entity.DryRun,
            AllSucceeded: entity.AllSucceeded,
            ActionResults: results,
            ExecutedAt: entity.ExecutedAt);
    }
}
