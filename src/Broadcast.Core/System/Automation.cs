namespace Broadcast.Core;

public enum AutomationTriggerKind
{
    AlarmActive = 0,
    ConnectionLost = 1,
    SignalLos = 2,
    ParameterThreshold = 3
}

public enum AutomationComparisonOperator
{
    Gt = 0,
    Gte = 1,
    Lt = 2,
    Lte = 3,
    Eq = 4
}

public enum AutomationActionKind
{
    ExecuteSalvo = 0,
    RouteCrosspoint = 1,
    SendTally = 2,
    LockOutput = 3
}

public sealed record AutomationActionSpec(
    AutomationActionKind Kind,
    string? SalvoId = null,
    string? TargetDeviceId = null,
    int? DestinationIndex = null,
    int? SourceIndex = null,
    string Level = "Video",
    bool? LockState = null,
    int? TallyIndex = null,
    int TallyScreen = 0,
    string? TallyText = null,
    TallyState? TallyState = null);

public sealed record AutomationRule(
    string Id,
    string Name,
    bool Enabled,
    string SourceDeviceId,
    AutomationTriggerKind TriggerKind,
    string? AlarmCode,
    string? ParameterId,
    AutomationComparisonOperator? ComparisonOperator,
    double? ThresholdValue,
    int? PortIndex,
    int HoldOffSeconds,
    int CooldownSeconds,
    IReadOnlyList<AutomationActionSpec> Actions,
    DateTimeOffset? UpdatedAt = null);

public sealed record AutomationActionResult(
    AutomationActionKind Kind,
    bool Succeeded,
    string Message);

public sealed record AutomationExecutionRecord(
    long Id,
    string RuleId,
    string RuleName,
    string SourceDeviceId,
    string TriggerSummary,
    bool DryRun,
    bool AllSucceeded,
    IReadOnlyList<AutomationActionResult> ActionResults,
    DateTimeOffset ExecutedAt);

public readonly record struct AutomationRuleRuntimeState(
    DateTimeOffset? ConditionActiveSince,
    DateTimeOffset? LastTriggeredAt)
{
    public static readonly AutomationRuleRuntimeState Empty = new(null, null);
}

public readonly record struct AutomationEvaluationOutcome(
    bool ShouldFire,
    AutomationRuleRuntimeState NextState);

public static class AutomationRuleEvaluator
{
    public static bool MatchesThreshold(
        AutomationComparisonOperator op,
        double threshold,
        double value) =>
        op switch
        {
            AutomationComparisonOperator.Gt => value > threshold,
            AutomationComparisonOperator.Gte => value >= threshold,
            AutomationComparisonOperator.Lt => value < threshold,
            AutomationComparisonOperator.Lte => value <= threshold,
            AutomationComparisonOperator.Eq => Math.Abs(value - threshold) < 1e-9,
            _ => false
        };

    public static AutomationEvaluationOutcome EvaluateCondition(
        AutomationRule rule,
        bool conditionMet,
        DateTimeOffset now,
        AutomationRuleRuntimeState state)
    {
        ArgumentNullException.ThrowIfNull(rule);

        if (!rule.Enabled)
        {
            return new AutomationEvaluationOutcome(
                false,
                new AutomationRuleRuntimeState(null, state.LastTriggeredAt));
        }

        if (!conditionMet)
        {
            return new AutomationEvaluationOutcome(
                false,
                new AutomationRuleRuntimeState(null, state.LastTriggeredAt));
        }

        var activeSince = state.ConditionActiveSince ?? now;

        // Already fired during this continuous active episode.
        if (state.LastTriggeredAt.HasValue && state.LastTriggeredAt.Value >= activeSince)
        {
            return new AutomationEvaluationOutcome(
                false,
                new AutomationRuleRuntimeState(activeSince, state.LastTriggeredAt));
        }

        // Wait until hold-off duration elapses.
        if (rule.HoldOffSeconds > 0 && (now - activeSince) < TimeSpan.FromSeconds(rule.HoldOffSeconds))
        {
            return new AutomationEvaluationOutcome(
                false,
                new AutomationRuleRuntimeState(activeSince, state.LastTriggeredAt));
        }

        // Respect cooldown window after last firing.
        if (state.LastTriggeredAt.HasValue &&
            rule.CooldownSeconds > 0 &&
            (now - state.LastTriggeredAt.Value) < TimeSpan.FromSeconds(rule.CooldownSeconds))
        {
            return new AutomationEvaluationOutcome(
                false,
                new AutomationRuleRuntimeState(activeSince, state.LastTriggeredAt));
        }

        return new AutomationEvaluationOutcome(
            true,
            new AutomationRuleRuntimeState(activeSince, now));
    }
}
