using Broadcast.Core;

namespace Broadcast.Contracts.Persistence;

public interface IAutomationRuleRepository
{
    Task<IReadOnlyList<AutomationRule>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<AutomationRule?> GetByIdAsync(string id, CancellationToken cancellationToken = default);
    Task<AutomationRule> UpsertAsync(AutomationRule rule, CancellationToken cancellationToken = default);
    Task<bool> DeleteAsync(string id, CancellationToken cancellationToken = default);
    Task<AutomationExecutionRecord> AppendExecutionAsync(AutomationExecutionRecord record, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AutomationExecutionRecord>> QueryExecutionsAsync(string? ruleId = null, int limit = 100, CancellationToken cancellationToken = default);
}
