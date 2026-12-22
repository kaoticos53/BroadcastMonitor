using System.Text.Json;
using Broadcast.Core;

namespace Broadcast.Infrastructure.Notifications;

public static class NotificationPayloadFormatter
{
    public static string FormatHttpPayload(NotificationChannelKind kind, NotificationMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        var headline = $"[{message.Severity.ToString().ToUpperInvariant()}] {message.DeviceId} · {message.AlarmCode}";
        var fullText = $"{headline}: {message.Summary}";

        return kind switch
        {
            NotificationChannelKind.Slack => JsonSerializer.Serialize(new
            {
                text = fullText,
                blocks = new object[]
                {
                    new
                    {
                        type = "section",
                        text = new { type = "mrkdwn", text = $"*{headline}*\n{message.Summary}" }
                    }
                }
            }),
            NotificationChannelKind.Teams => JsonSerializer.Serialize(new Dictionary<string, object?>
            {
                ["@type"] = "MessageCard",
                ["@context"] = "http://schema.org/extensions",
                ["themeColor"] = GetHexColor(message.Severity),
                ["summary"] = headline,
                ["title"] = headline,
                ["text"] = message.Summary
            }),
            NotificationChannelKind.Discord => JsonSerializer.Serialize(new
            {
                content = fullText,
                embeds = new[]
                {
                    new
                    {
                        title = headline,
                        description = message.Summary,
                        color = GetDecimalColor(message.Severity),
                        timestamp = message.OccurredAt.ToUniversalTime().ToString("O")
                    }
                }
            }),
            _ => JsonSerializer.Serialize(new
            {
                eventType = message.EventType,
                deviceId = message.DeviceId,
                alarmId = message.AlarmId,
                alarmCode = message.AlarmCode,
                severity = message.Severity.ToString(),
                summary = message.Summary,
                occurredAt = message.OccurredAt.ToUniversalTime().ToString("O"),
                isTest = message.IsTest
            })
        };
    }

    public static string FormatSyslogRfc5424(
        NotificationMessage message,
        string hostName = "broadcast-monitor",
        string appName = "BroadcastMonitor")
    {
        ArgumentNullException.ThrowIfNull(message);

        const int facilityLocal0 = 16;
        var syslogSeverity = message.Severity switch
        {
            AlarmSeverity.Critical => 2,
            AlarmSeverity.Warning => 4,
            AlarmSeverity.Ok => 6,
            _ => 5
        };

        var pri = facilityLocal0 * 8 + syslogSeverity;
        var timestamp = message.OccurredAt.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
        var safeDevice = SanitizeParamValue(message.DeviceId);
        var safeCode = string.IsNullOrWhiteSpace(message.AlarmCode) ? "-" : message.AlarmCode.Replace(' ', '_');
        var safeMsg = message.Summary.Replace('\r', ' ').Replace('\n', ' ');

        return $"<{pri}>1 {timestamp} {hostName} {appName} - {safeCode} [broadcast@32473 deviceId=\"{safeDevice}\" severity=\"{message.Severity}\"] {safeMsg}";
    }

    private static string GetHexColor(AlarmSeverity severity) => severity switch
    {
        AlarmSeverity.Critical => "F85149",
        AlarmSeverity.Warning => "D29922",
        AlarmSeverity.Ok => "2EA043",
        _ => "8B9BB0"
    };

    private static int GetDecimalColor(AlarmSeverity severity) => severity switch
    {
        AlarmSeverity.Critical => 0xF85149,
        AlarmSeverity.Warning => 0xD29922,
        AlarmSeverity.Ok => 0x2EA043,
        _ => 0x8B9BB0
    };

    private static string SanitizeParamValue(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
             .Replace("\"", "\\\"", StringComparison.Ordinal)
             .Replace("]", "\\]", StringComparison.Ordinal);
}
