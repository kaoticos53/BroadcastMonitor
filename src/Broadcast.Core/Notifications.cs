namespace Broadcast.Core;

public enum NotificationChannelKind
{
    WebhookGeneric = 0,
    Slack = 1,
    Teams = 2,
    Discord = 3,
    SyslogUdp = 4
}

public sealed record NotificationChannelConfig(
    string Id,
    string Name,
    NotificationChannelKind Kind,
    string TargetUrlOrHost,
    int? Port,
    AlarmSeverity MinSeverity,
    bool SuppressDownstream,
    int CooldownSeconds,
    bool Enabled,
    DateTimeOffset UpdatedAt);

public enum NotificationDecisionKind
{
    Send = 0,
    SuppressedBySeverity = 1,
    SuppressedByDownstreamCorrelation = 2,
    SuppressedByCooldown = 3,
    Disabled = 4
}

public sealed record AlarmCorrelationDecision(
    NotificationDecisionKind Decision,
    string Reason,
    IReadOnlyList<string> RootCauseDeviceIds);

public sealed record NotificationDeliveryResult(
    string ChannelId,
    bool Succeeded,
    string? Message,
    DateTimeOffset DeliveredAt);

public sealed record NotificationMessage(
    string EventType,
    string DeviceId,
    string AlarmId,
    string AlarmCode,
    AlarmSeverity Severity,
    string Summary,
    DateTimeOffset OccurredAt,
    bool IsTest = false);

public static class NotificationSecretMasker
{
    public static string MaskTarget(NotificationChannelKind kind, string targetUrlOrHost)
    {
        if (string.IsNullOrWhiteSpace(targetUrlOrHost))
        {
            return "***";
        }

        if (kind == NotificationChannelKind.SyslogUdp)
        {
            return targetUrlOrHost.Trim();
        }

        if (!Uri.TryCreate(targetUrlOrHost.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return "***";
        }

        var authority = uri.IsDefaultPort ? uri.Host : $"{uri.Host}:{uri.Port}";
        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        string maskedPath;
        if (segments.Length == 0)
        {
            maskedPath = string.Empty;
        }
        else if (segments.Length == 1)
        {
            maskedPath = "/" + segments[0];
        }
        else if (segments.Length >= 4)
        {
            // E.g. Slack /services/T.../B.../SECRET or Discord /api/webhooks/123/SECRET
            var keepCount = Math.Max(1, segments.Length - 2);
            var kept = segments.Take(keepCount);
            var masked = Enumerable.Repeat("***", segments.Length - keepCount);
            maskedPath = "/" + string.Join('/', kept.Concat(masked));
        }
        else
        {
            var kept = segments.Take(segments.Length - 1);
            maskedPath = "/" + string.Join('/', kept.Concat(["***"]));
        }

        var maskedQuery = string.IsNullOrEmpty(uri.Query) ? string.Empty : "?[REDACTED]";
        return $"{uri.Scheme}://{authority}{maskedPath}{maskedQuery}";
    }

    public static bool IsMaskedPlaceholder(string? value) =>
        string.IsNullOrWhiteSpace(value) ||
        value.Contains("***", StringComparison.Ordinal) ||
        value.Contains("[REDACTED]", StringComparison.Ordinal);
}

public static class AlarmCorrelationPolicy
{
    public static int SeverityRank(AlarmSeverity severity) => severity switch
    {
        AlarmSeverity.Ok => 0,
        AlarmSeverity.Unknown => 1,
        AlarmSeverity.Warning => 2,
        AlarmSeverity.Critical => 3,
        _ => 0
    };

    public static bool MeetsMinSeverity(AlarmSeverity severity, AlarmSeverity minSeverity) =>
        SeverityRank(severity) >= SeverityRank(minSeverity);

    public static string BuildCooldownKey(string channelId, string deviceId, string alarmCode) =>
        $"{channelId}:{deviceId}:{alarmCode}";

    public static AlarmCorrelationDecision Evaluate(
        NotificationChannelConfig channel,
        Alarm alarm,
        TopologyLayout? topology,
        IReadOnlyDictionary<string, SignalDeviceState>? deviceStates,
        IReadOnlyDictionary<string, DateTimeOffset> lastSentByKey,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(alarm);
        ArgumentNullException.ThrowIfNull(lastSentByKey);

        if (!channel.Enabled)
        {
            return new AlarmCorrelationDecision(
                NotificationDecisionKind.Disabled,
                "Channel is disabled.",
                Array.Empty<string>());
        }

        if (!MeetsMinSeverity(alarm.Severity, channel.MinSeverity))
        {
            return new AlarmCorrelationDecision(
                NotificationDecisionKind.SuppressedBySeverity,
                $"Alarm severity '{alarm.Severity}' is below channel minimum '{channel.MinSeverity}'.",
                Array.Empty<string>());
        }

        if (channel.SuppressDownstream && topology is not null && deviceStates is not null)
        {
            // Exclude alarm.DeviceId so ComputeDownstreamImpact evaluates only upstream root causes.
            var statesExcludingTarget = new Dictionary<string, SignalDeviceState>(deviceStates.Count, StringComparer.Ordinal);
            foreach (var (id, state) in deviceStates)
            {
                if (!string.Equals(id, alarm.DeviceId, StringComparison.Ordinal))
                {
                    statesExcludingTarget[id] = state;
                }
            }

            var impact = SignalPathTracer.ComputeDownstreamImpact(topology, statesExcludingTarget);
            if (impact.ImpactedNodeIds.Contains(alarm.DeviceId))
            {
                var roots = impact.RootCauseNodeIds.OrderBy(r => r, StringComparer.Ordinal).ToArray();
                return new AlarmCorrelationDecision(
                    NotificationDecisionKind.SuppressedByDownstreamCorrelation,
                    $"Suppressed as downstream impact of root cause(s): {string.Join(", ", roots)}.",
                    roots);
            }
        }

        if (channel.CooldownSeconds > 0)
        {
            var key = BuildCooldownKey(channel.Id, alarm.DeviceId, alarm.Code);
            if (lastSentByKey.TryGetValue(key, out var lastSent) &&
                (now - lastSent) < TimeSpan.FromSeconds(channel.CooldownSeconds))
            {
                return new AlarmCorrelationDecision(
                    NotificationDecisionKind.SuppressedByCooldown,
                    $"Suppressed by anti-flapping cooldown ({channel.CooldownSeconds}s).",
                    Array.Empty<string>());
            }
        }

        return new AlarmCorrelationDecision(
            NotificationDecisionKind.Send,
            "Dispatch approved.",
            Array.Empty<string>());
    }
}
