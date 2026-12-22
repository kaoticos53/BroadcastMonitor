namespace Broadcast.Core;

public sealed record DeviceAvailabilitySummary(
    string DeviceId,
    string DeviceName,
    double UptimePercent,
    double DowntimeSeconds,
    int CriticalAlarmCount,
    ConnectionState ConnectionState);

public sealed record AvailabilityMetricsReport(
    string Window,
    DateTimeOffset GeneratedAt,
    double OverallUptimePercent,
    IReadOnlyList<DeviceAvailabilitySummary> Devices);

public static class AvailabilityCalculator
{
    public static bool TryParseWindow(string? window, out string normalizedWindow, out TimeSpan duration)
    {
        var value = string.IsNullOrWhiteSpace(window) ? "24h" : window.Trim().ToLowerInvariant();
        switch (value)
        {
            case "1h":
                normalizedWindow = "1h";
                duration = TimeSpan.FromHours(1);
                return true;
            case "24h":
                normalizedWindow = "24h";
                duration = TimeSpan.FromHours(24);
                return true;
            case "7d":
                normalizedWindow = "7d";
                duration = TimeSpan.FromDays(7);
                return true;
            default:
                normalizedWindow = string.Empty;
                duration = TimeSpan.Zero;
                return false;
        }
    }

    public static AvailabilityMetricsReport Calculate(
        string window,
        TimeSpan duration,
        DateTimeOffset now,
        IReadOnlyList<Device> devices,
        IReadOnlyList<AlarmHistoryEntry> historyEntries,
        IReadOnlyList<Alarm>? activeAlarms = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(window);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(duration, TimeSpan.Zero);
        ArgumentNullException.ThrowIfNull(devices);
        ArgumentNullException.ThrowIfNull(historyEntries);

        var windowEnd = now;
        var windowStart = now - duration;
        var totalSeconds = duration.TotalSeconds;

        var historyByDevice = historyEntries
            .Where(e => e.Severity == AlarmSeverity.Critical)
            .GroupBy(e => e.DeviceId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.Ordinal);

        var activeByDevice = (activeAlarms ?? Array.Empty<Alarm>())
            .Where(a => a.Severity == AlarmSeverity.Critical && a.State != AlarmState.Cleared)
            .GroupBy(a => a.DeviceId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.Ordinal);

        var summaries = new List<DeviceAvailabilitySummary>(devices.Count);

        foreach (var device in devices)
        {
            var intervalsByAlarm = new Dictionary<string, (DateTimeOffset Start, DateTimeOffset End)>(StringComparer.Ordinal);

            if (historyByDevice.TryGetValue(device.Id, out var devHistory))
            {
                foreach (var group in devHistory.GroupBy(e => e.AlarmId, StringComparer.Ordinal))
                {
                    var raisedAt = group.Min(e => e.RaisedAt);
                    var clearedTimes = group
                        .Where(e => e.ClearedAt.HasValue)
                        .Select(e => e.ClearedAt!.Value)
                        .ToArray();
                    var endAt = clearedTimes.Length > 0 ? clearedTimes.Max() : windowEnd;
                    intervalsByAlarm[group.Key] = (raisedAt, endAt);
                }
            }

            if (activeByDevice.TryGetValue(device.Id, out var devActive))
            {
                foreach (var alarm in devActive)
                {
                    if (intervalsByAlarm.TryGetValue(alarm.Id, out var existing))
                    {
                        var start = alarm.RaisedAt < existing.Start ? alarm.RaisedAt : existing.Start;
                        intervalsByAlarm[alarm.Id] = (start, windowEnd);
                    }
                    else
                    {
                        intervalsByAlarm[alarm.Id] = (alarm.RaisedAt, windowEnd);
                    }
                }
            }

            var clipped = new List<(DateTimeOffset Start, DateTimeOffset End)>(intervalsByAlarm.Count);
            foreach (var (rawStart, rawEnd) in intervalsByAlarm.Values)
            {
                var start = rawStart < windowStart ? windowStart : rawStart;
                var end = rawEnd > windowEnd ? windowEnd : rawEnd;
                if (end > start)
                {
                    clipped.Add((start, end));
                }
            }

            var criticalCount = clipped.Count;
            var downtimeSeconds = SumMergedDurationSeconds(clipped);
            var clampedDowntime = Math.Clamp(downtimeSeconds, 0.0, totalSeconds);
            var uptimePercent = Math.Round(Math.Clamp((1.0 - clampedDowntime / totalSeconds) * 100.0, 0.0, 100.0), 2);

            summaries.Add(new DeviceAvailabilitySummary(
                DeviceId: device.Id,
                DeviceName: device.Name,
                UptimePercent: uptimePercent,
                DowntimeSeconds: Math.Round(clampedDowntime, 2),
                CriticalAlarmCount: criticalCount,
                ConnectionState: device.ConnectionState));
        }

        var ordered = summaries
            .OrderBy(s => s.DeviceName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(s => s.DeviceId, StringComparer.Ordinal)
            .ToArray();

        var overall = ordered.Length == 0
            ? 100.0
            : Math.Round(ordered.Average(s => s.UptimePercent), 2);

        return new AvailabilityMetricsReport(window, now, overall, ordered);
    }

    private static double SumMergedDurationSeconds(List<(DateTimeOffset Start, DateTimeOffset End)> intervals)
    {
        if (intervals.Count == 0)
        {
            return 0.0;
        }

        intervals.Sort((a, b) => a.Start.CompareTo(b.Start));

        var currentStart = intervals[0].Start;
        var currentEnd = intervals[0].End;
        var total = 0.0;

        for (var i = 1; i < intervals.Count; i++)
        {
            var next = intervals[i];
            if (next.Start <= currentEnd)
            {
                if (next.End > currentEnd)
                {
                    currentEnd = next.End;
                }
            }
            else
            {
                total += (currentEnd - currentStart).TotalSeconds;
                currentStart = next.Start;
                currentEnd = next.End;
            }
        }

        total += (currentEnd - currentStart).TotalSeconds;
        return total;
    }
}
