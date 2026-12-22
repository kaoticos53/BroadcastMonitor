namespace Broadcast.Core;

public sealed record TieLineRouteRequest(
    string TopologyId,
    string SourceDeviceId,
    int SourcePortIndex,
    string TargetDeviceId,
    int TargetPortIndex,
    string Level = "Video");

public sealed record TieLineHopCommand(
    string DeviceId,
    int SourcePortIndex,
    int DestinationPortIndex,
    string Level,
    string? EdgeId = null,
    string? NextDeviceId = null,
    int? NextInputPortIndex = null);

public sealed record TieLineRoutePlan(
    bool Succeeded,
    IReadOnlyList<TieLineHopCommand> Hops,
    string? Error = null)
{
    public int TotalHops => Hops.Count;
}

public sealed record TieLineHopExecutionResult(
    string DeviceId,
    int SourcePortIndex,
    int DestinationPortIndex,
    string Level,
    bool Succeeded,
    int? PreviousSourcePortIndex = null,
    string? Error = null);

public sealed record TieLineExecutionResult(
    bool AllSucceeded,
    bool RolledBack,
    IReadOnlyList<TieLineHopExecutionResult> HopResults,
    DateTimeOffset ExecutedAt,
    string? Error = null);

public static class TieLinePathResolver
{
    public static TieLineRoutePlan Resolve(
        TopologyLayout layout,
        IReadOnlyDictionary<string, IReadOnlyList<Crosspoint>> crosspointsByDevice,
        IReadOnlyDictionary<string, IReadOnlyList<RouterPort>> portsByDevice,
        TieLineRouteRequest request)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(crosspointsByDevice);
        ArgumentNullException.ThrowIfNull(portsByDevice);
        ArgumentNullException.ThrowIfNull(request);

        var level = string.IsNullOrWhiteSpace(request.Level) ? "Video" : request.Level.Trim();

        if (string.IsNullOrWhiteSpace(request.SourceDeviceId) || string.IsNullOrWhiteSpace(request.TargetDeviceId))
        {
            return new TieLineRoutePlan(false, [], "SourceDeviceId and TargetDeviceId are required.");
        }

        if (request.SourcePortIndex < 0 || request.TargetPortIndex < 0)
        {
            return new TieLineRoutePlan(false, [], "SourcePortIndex and TargetPortIndex must be non-negative.");
        }

        if (IsOutputLocked(request.TargetDeviceId, request.TargetPortIndex, level, crosspointsByDevice, portsByDevice))
        {
            return new TieLineRoutePlan(
                false,
                [],
                $"Target destination {request.TargetDeviceId} output {request.TargetPortIndex} ({level}) is locked.");
        }

        if (string.Equals(request.SourceDeviceId, request.TargetDeviceId, StringComparison.Ordinal))
        {
            return new TieLineRoutePlan(
                true,
                [new TieLineHopCommand(request.SourceDeviceId, request.SourcePortIndex, request.TargetPortIndex, level)]);
        }

        var outgoing = layout.Edges
            .Where(e =>
                SignalPathTracer.IsSignalEdge(e) &&
                e.SourcePortIndex.HasValue &&
                e.TargetPortIndex.HasValue &&
                LevelMatches(e.Level, level))
            .OrderBy(e => e.SourcePortIndex!.Value)
            .ThenBy(e => e.TargetDeviceId, StringComparer.Ordinal)
            .ThenBy(e => e.TargetPortIndex!.Value)
            .ThenBy(e => e.Id, StringComparer.Ordinal)
            .GroupBy(e => e.SourceDeviceId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.Ordinal);

        var visitedDevices = new HashSet<string>(StringComparer.Ordinal) { request.SourceDeviceId };
        var queue = new Queue<(string DeviceId, int EntrySourcePort, List<TieLineHopCommand> Hops)>();
        queue.Enqueue((request.SourceDeviceId, request.SourcePortIndex, []));

        var sawLockedTieLine = false;

        while (queue.Count > 0)
        {
            var (currentDevice, entryPort, hopsSoFar) = queue.Dequeue();
            if (!outgoing.TryGetValue(currentDevice, out var edges))
            {
                continue;
            }

            foreach (var edge in edges)
            {
                var srcOut = edge.SourcePortIndex!.Value;
                var dstIn = edge.TargetPortIndex!.Value;

                if (IsOutputLocked(currentDevice, srcOut, level, crosspointsByDevice, portsByDevice))
                {
                    sawLockedTieLine = true;
                    continue;
                }

                var hop = new TieLineHopCommand(
                    DeviceId: currentDevice,
                    SourcePortIndex: entryPort,
                    DestinationPortIndex: srcOut,
                    Level: level,
                    EdgeId: edge.Id,
                    NextDeviceId: edge.TargetDeviceId,
                    NextInputPortIndex: dstIn);

                if (string.Equals(edge.TargetDeviceId, request.TargetDeviceId, StringComparison.Ordinal))
                {
                    var finalHops = new List<TieLineHopCommand>(hopsSoFar)
                    {
                        hop,
                        new TieLineHopCommand(
                            DeviceId: request.TargetDeviceId,
                            SourcePortIndex: dstIn,
                            DestinationPortIndex: request.TargetPortIndex,
                            Level: level)
                    };
                    return new TieLineRoutePlan(true, finalHops);
                }

                if (visitedDevices.Add(edge.TargetDeviceId))
                {
                    var nextHops = new List<TieLineHopCommand>(hopsSoFar) { hop };
                    queue.Enqueue((edge.TargetDeviceId, dstIn, nextHops));
                }
            }
        }

        var error = sawLockedTieLine
            ? $"No unlocked tie-line path available from '{request.SourceDeviceId}' to '{request.TargetDeviceId}' on level '{level}'."
            : $"No tie-line path found from '{request.SourceDeviceId}' to '{request.TargetDeviceId}' on level '{level}'.";
        return new TieLineRoutePlan(false, [], error);
    }

    private static bool LevelMatches(string? edgeLevel, string requestedLevel) =>
        string.IsNullOrWhiteSpace(edgeLevel) ||
        string.Equals(edgeLevel.Trim(), requestedLevel, StringComparison.OrdinalIgnoreCase);

    private static bool IsOutputLocked(
        string deviceId,
        int outputIndex,
        string level,
        IReadOnlyDictionary<string, IReadOnlyList<Crosspoint>> crosspointsByDevice,
        IReadOnlyDictionary<string, IReadOnlyList<RouterPort>> portsByDevice)
    {
        if (crosspointsByDevice.TryGetValue(deviceId, out var xpts))
        {
            var cp = xpts.FirstOrDefault(c =>
                c.DestinationIndex == outputIndex &&
                string.Equals(c.Level, level, StringComparison.OrdinalIgnoreCase));
            if (cp is not null && cp.IsLocked)
            {
                return true;
            }
        }

        if (portsByDevice.TryGetValue(deviceId, out var ports))
        {
            var port = ports.FirstOrDefault(p =>
                p.Direction == RouterPortDirection.Output &&
                p.Index == outputIndex &&
                (string.IsNullOrWhiteSpace(p.Level) || string.Equals(p.Level, level, StringComparison.OrdinalIgnoreCase)));
            if (port is not null && port.IsLocked)
            {
                return true;
            }
        }

        return false;
    }
}
