using Broadcast.Core;

namespace Broadcast.Contracts;

public interface IAutomationEngine
{
    Task<AutomationExecutionRecord> ExecuteRuleAsync(
        AutomationRule rule,
        string triggerSummary,
        bool dryRun,
        CancellationToken cancellationToken = default);

    Task EvaluatePendingAsync(CancellationToken cancellationToken = default);

    void NotifyRulesChanged();
}
