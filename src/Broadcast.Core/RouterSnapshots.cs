namespace Broadcast.Core;

[Flags]
public enum RouterRestoreScope
{
    None = 0,
    Labels = 1,
    Crosspoints = 2,
    Locks = 4,
    TakeMode = 8,
    SerialDirections = 16,
    All = Labels | Crosspoints | Locks | TakeMode | SerialDirections
}

public sealed record RouterSnapshot(
    string Id,
    string DeviceId,
    string Name,
    string? Description,
    DateTimeOffset CapturedAt,
    IReadOnlyList<RouterPort> Ports,
    IReadOnlyList<Crosspoint> Crosspoints,
    RouterConfigurationSnapshot? Configuration);

public sealed record RouterDiffItem(
    string Category,
    string Key,
    string? ExpectedValue,
    string? ActualValue,
    string ChangeKind);

public sealed record RouterSnapshotDiff(
    string SnapshotId,
    string SnapshotName,
    string DeviceId,
    bool HasDrift,
    IReadOnlyList<RouterDiffItem> Items,
    DateTimeOffset ComparedAt);

public sealed record RouterRestoreResult(
    string SnapshotId,
    string DeviceId,
    RouterRestoreScope Scope,
    bool Succeeded,
    int AppliedCount,
    int FailedCount,
    IReadOnlyList<string> Messages,
    DateTimeOffset RestoredAt);

public static class RouterSnapshotDiffCalculator
{
    public static RouterSnapshotDiff Calculate(
        RouterSnapshot expected,
        IReadOnlyList<RouterPort> livePorts,
        IReadOnlyList<Crosspoint> liveCrosspoints,
        RouterConfigurationSnapshot? liveConfig,
        DateTimeOffset comparedAt)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(livePorts);
        ArgumentNullException.ThrowIfNull(liveCrosspoints);

        var items = new List<RouterDiffItem>();

        // 1. Labels
        var livePortsByKey = livePorts.ToDictionary(
            p => (p.Direction, Level: NormalizeLevel(p.Level), p.Index),
            p => p);
        foreach (var expPort in expected.Ports.OrderBy(p => p.Direction).ThenBy(p => p.Level).ThenBy(p => p.Index))
        {
            var key = (expPort.Direction, Level: NormalizeLevel(expPort.Level), expPort.Index);
            var keyStr = $"{expPort.Direction}:{key.Level}:{expPort.Index}";
            if (!livePortsByKey.TryGetValue(key, out var actPort))
            {
                items.Add(new RouterDiffItem("Label", keyStr, expPort.Label, null, "Missing"));
            }
            else if (!string.Equals(expPort.Label, actPort.Label, StringComparison.Ordinal))
            {
                items.Add(new RouterDiffItem("Label", keyStr, expPort.Label, actPort.Label, "Modified"));
            }
        }

        // 2. Crosspoints & Locks
        var liveXptsByKey = liveCrosspoints.ToDictionary(
            c => (Level: NormalizeLevel(c.Level), c.DestinationIndex),
            c => c);
        foreach (var expXpt in expected.Crosspoints.OrderBy(c => c.Level).ThenBy(c => c.DestinationIndex))
        {
            var key = (Level: NormalizeLevel(expXpt.Level), expXpt.DestinationIndex);
            var keyStr = $"{key.Level}:{expXpt.DestinationIndex}";
            if (!liveXptsByKey.TryGetValue(key, out var actXpt))
            {
                items.Add(new RouterDiffItem("Crosspoint", keyStr, expXpt.SourceIndex.ToString(), null, "Missing"));
                continue;
            }

            if (expXpt.SourceIndex != actXpt.SourceIndex)
            {
                items.Add(new RouterDiffItem("Crosspoint", keyStr, expXpt.SourceIndex.ToString(), actXpt.SourceIndex.ToString(), "Modified"));
            }

            if (expXpt.IsLocked != actXpt.IsLocked)
            {
                items.Add(new RouterDiffItem("Lock", keyStr, expXpt.IsLocked ? "Locked" : "Unlocked", actXpt.IsLocked ? "Locked" : "Unlocked", "Modified"));
            }
        }

        // 3. Configuration: TakeMode & SerialDirections
        if (expected.Configuration is not null && liveConfig is not null)
        {
            if (expected.Configuration.TakeMode != liveConfig.TakeMode)
            {
                items.Add(new RouterDiffItem("TakeMode", "Global", expected.Configuration.TakeMode.ToString(), liveConfig.TakeMode.ToString(), "Modified"));
            }

            foreach (var (idx, expMode) in expected.Configuration.OutputTakeModes.OrderBy(kv => kv.Key))
            {
                var hasAct = liveConfig.OutputTakeModes.TryGetValue(idx, out var actMode);
                if (!hasAct || expMode != actMode)
                {
                    items.Add(new RouterDiffItem("TakeMode", $"Output:{idx}", expMode.ToString(), hasAct ? actMode.ToString() : null, hasAct ? "Modified" : "Missing"));
                }
            }

            foreach (var (idx, expDir) in expected.Configuration.SerialPortDirections.OrderBy(kv => kv.Key))
            {
                var hasAct = liveConfig.SerialPortDirections.TryGetValue(idx, out var actDir);
                if (!hasAct || expDir != actDir)
                {
                    items.Add(new RouterDiffItem("SerialDirection", $"Serial:{idx}", expDir.ToString(), hasAct ? actDir.ToString() : null, hasAct ? "Modified" : "Missing"));
                }
            }
        }

        return new RouterSnapshotDiff(
            SnapshotId: expected.Id,
            SnapshotName: expected.Name,
            DeviceId: expected.DeviceId,
            HasDrift: items.Count > 0,
            Items: items,
            ComparedAt: comparedAt);
    }

    private static string NormalizeLevel(string? level) =>
        string.IsNullOrWhiteSpace(level) ? "Video" : level.Trim();
}
