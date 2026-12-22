namespace Broadcast.Core;

public enum SignalPresence
{
    Present = 0,
    Bars = 1,
    Black = 2,
    LossOfSignal = 3,
    Degraded = 4
}

public sealed record SignalEssence(
    string SourceDeviceId,
    int SourcePortIndex,
    string SignalName,
    string VideoFormat,
    string MediaLabel,
    SignalPresence Presence,
    int AudioChannels,
    double? AudioLevelDbfs,
    bool SyncLocked,
    TallyState TallyState,
    DateTimeOffset UpdatedAt);

public sealed record SignalProbeResult(
    string TopologyId,
    string NodeId,
    int? PortIndex,
    string Direction,
    SignalEssence? Essence,
    IReadOnlyList<SignalTraceHop> PathHops,
    bool IsImpacted,
    string? ImpactReason);

public static class SignalEssenceResolver
{
    public static IReadOnlyDictionary<string, SignalEssence?> ResolveEdgeSignals(
        TopologyLayout layout,
        IReadOnlyDictionary<string, SignalDeviceState> deviceStates,
        IReadOnlyDictionary<(string DeviceId, int PortIndex), SignalEssence> sourceEssences)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(deviceStates);
        ArgumentNullException.ThrowIfNull(sourceEssences);

        var result = new Dictionary<string, SignalEssence?>(StringComparer.Ordinal);
        var impact = SignalPathTracer.ComputeDownstreamImpact(layout, deviceStates);

        foreach (var edge in layout.Edges)
        {
            if (!SignalPathTracer.IsSignalEdge(edge))
            {
                continue;
            }

            var level = string.IsNullOrWhiteSpace(edge.Level)
                ? (edge.SignalType == SignalType.Audio ? "Audio" : "Video")
                : edge.Level;

            var probe = ProbePointCore(
                layout,
                deviceStates,
                sourceEssences,
                impact,
                edge.SourceDeviceId,
                edge.SourcePortIndex,
                isOutputPort: true,
                level);

            var essence = probe.Essence;
            if (essence is not null && impact.ImpactedEdgeIds.Contains(edge.Id))
            {
                essence = essence with
                {
                    Presence = SignalPresence.LossOfSignal,
                    SyncLocked = false
                };
            }

            result[edge.Id] = essence;
        }

        return result;
    }

    public static SignalProbeResult ProbePoint(
        TopologyLayout layout,
        IReadOnlyDictionary<string, SignalDeviceState> deviceStates,
        IReadOnlyDictionary<(string DeviceId, int PortIndex), SignalEssence> sourceEssences,
        string nodeId,
        int? portIndex = null,
        bool isOutputPort = false,
        string level = "Video")
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(deviceStates);
        ArgumentNullException.ThrowIfNull(sourceEssences);
        ArgumentException.ThrowIfNullOrWhiteSpace(nodeId);

        var impact = SignalPathTracer.ComputeDownstreamImpact(layout, deviceStates);
        return ProbePointCore(layout, deviceStates, sourceEssences, impact, nodeId, portIndex, isOutputPort, level);
    }

    private static SignalProbeResult ProbePointCore(
        TopologyLayout layout,
        IReadOnlyDictionary<string, SignalDeviceState> deviceStates,
        IReadOnlyDictionary<(string DeviceId, int PortIndex), SignalEssence> sourceEssences,
        TopologyImpactResult impact,
        string nodeId,
        int? portIndex,
        bool isOutputPort,
        string level)
    {
        var normalizedLevel = string.IsNullOrWhiteSpace(level) ? "Video" : level.Trim();
        var incoming = BuildIncomingLookup(layout.Edges);
        var nodesById = layout.Nodes.ToDictionary(n => n.DeviceId, StringComparer.Ordinal);

        var pathHops = new List<SignalTraceHop>();
        var visited = new HashSet<(string NodeId, int? Port, bool IsOutput)>();
        var traversedNodes = new List<string>();
        var traversedEdges = new List<string>();

        var resolvedEssence = ResolveUpstreamEssence(
            nodeId,
            portIndex,
            isOutputPort,
            normalizedLevel,
            incoming,
            nodesById,
            deviceStates,
            sourceEssences,
            visited,
            pathHops,
            traversedNodes,
            traversedEdges);

        pathHops.Reverse();

        var isImpacted = false;
        string? impactReason = null;

        // Check direct or upstream root-cause faults (including Power / Reference impacts).
        string? offendingRoot = null;
        if (impact.RootCauseNodeIds.Contains(nodeId))
        {
            offendingRoot = nodeId;
        }
        else
        {
            offendingRoot = traversedNodes.FirstOrDefault(n => impact.RootCauseNodeIds.Contains(n));
        }

        if (offendingRoot is not null)
        {
            isImpacted = true;
            impactReason = $"Upstream fault at '{offendingRoot}'.";
        }
        else if (impact.ImpactedNodeIds.Contains(nodeId) ||
                 traversedNodes.Any(n => impact.ImpactedNodeIds.Contains(n)) ||
                 traversedEdges.Any(e => impact.ImpactedEdgeIds.Contains(e)))
        {
            isImpacted = true;
            var rootList = impact.RootCauseNodeIds.Count > 0
                ? string.Join(", ", impact.RootCauseNodeIds.OrderBy(id => id, StringComparer.Ordinal))
                : "upstream device";
            impactReason = $"Downstream impact from upstream fault ({rootList}).";
        }

        if (isImpacted && resolvedEssence is not null)
        {
            resolvedEssence = resolvedEssence with
            {
                Presence = SignalPresence.LossOfSignal,
                SyncLocked = false
            };
        }
        else if (resolvedEssence is not null)
        {
            if (resolvedEssence.Presence == SignalPresence.LossOfSignal)
            {
                isImpacted = true;
                impactReason = $"Signal source '{resolvedEssence.SourceDeviceId}' reports Loss of Signal.";
            }
            else if (!resolvedEssence.SyncLocked)
            {
                isImpacted = true;
                impactReason = $"Signal source '{resolvedEssence.SourceDeviceId}' lost sync lock.";
            }
        }

        return new SignalProbeResult(
            TopologyId: layout.Id,
            NodeId: nodeId,
            PortIndex: portIndex,
            Direction: isOutputPort ? "out" : "in",
            Essence: resolvedEssence,
            PathHops: pathHops,
            IsImpacted: isImpacted,
            ImpactReason: impactReason);
    }

    private static SignalEssence? ResolveUpstreamEssence(
        string nodeId,
        int? portIndex,
        bool isOutputPort,
        string level,
        IReadOnlyDictionary<string, List<TopologyEdge>> incoming,
        IReadOnlyDictionary<string, TopologyNodePosition> nodesById,
        IReadOnlyDictionary<string, SignalDeviceState> deviceStates,
        IReadOnlyDictionary<(string DeviceId, int PortIndex), SignalEssence> sourceEssences,
        HashSet<(string NodeId, int? Port, bool IsOutput)> visited,
        List<SignalTraceHop> pathHops,
        List<string> traversedNodes,
        List<string> traversedEdges)
    {
        if (!visited.Add((nodeId, portIndex, isOutputPort)))
        {
            return null;
        }

        traversedNodes.Add(nodeId);

        if (TryGetEssenceForNode(nodeId, portIndex, sourceEssences, out var directEssence))
        {
            return directEssence;
        }

        if (!incoming.TryGetValue(nodeId, out var edges) || edges.Count == 0)
        {
            // Synthesize placeholder essence for pure VirtualSource nodes with no active driver.
            if (nodesById.TryGetValue(nodeId, out var nodeMeta) && nodeMeta.Kind == TopologyNodeKind.VirtualSource)
            {
                return new SignalEssence(
                    SourceDeviceId: nodeId,
                    SourcePortIndex: portIndex ?? 0,
                    SignalName: nodeMeta.Label ?? nodeId,
                    VideoFormat: "1080p50",
                    MediaLabel: "SDI",
                    Presence: SignalPresence.Present,
                    AudioChannels: 8,
                    AudioLevelDbfs: null,
                    SyncLocked: true,
                    TallyState: TallyState.Off,
                    UpdatedAt: DateTimeOffset.UtcNow);
            }

            return null;
        }

        deviceStates.TryGetValue(nodeId, out var state);
        var crosspoints = state?.Crosspoints ?? [];
        var hasLevelCrosspoints = crosspoints.Any(cp => MatchesLevel(cp.Level, level));

        HashSet<int>? allowedInputPorts = null;
        if (isOutputPort && hasLevelCrosspoints)
        {
            allowedInputPorts = portIndex.HasValue
                ? crosspoints
                    .Where(cp => MatchesLevel(cp.Level, level) && cp.DestinationIndex == portIndex.Value)
                    .Select(cp => cp.SourceIndex)
                    .ToHashSet()
                : crosspoints
                    .Where(cp => MatchesLevel(cp.Level, level))
                    .Select(cp => cp.SourceIndex)
                    .ToHashSet();
        }
        else if (!isOutputPort && portIndex.HasValue)
        {
            allowedInputPorts = [portIndex.Value];
        }

        foreach (var edge in edges)
        {
            if (!SignalPathTracer.IsSignalEdge(edge) || !EdgeMatchesLevel(edge, level))
            {
                continue;
            }

            if (allowedInputPorts is not null &&
                edge.TargetPortIndex.HasValue &&
                !allowedInputPorts.Contains(edge.TargetPortIndex.Value))
            {
                continue;
            }

            if (isOutputPort && hasLevelCrosspoints && portIndex.HasValue && allowedInputPorts!.Count == 0)
            {
                continue;
            }

            traversedEdges.Add(edge.Id);
            pathHops.Add(new SignalTraceHop(
                edge.SourceDeviceId,
                InputPortIndex: null,
                edge.SourcePortIndex,
                edge.Id,
                edge.SignalType,
                edge.Level ?? level));

            var upstream = ResolveUpstreamEssence(
                edge.SourceDeviceId,
                edge.SourcePortIndex,
                isOutputPort: true,
                level,
                incoming,
                nodesById,
                deviceStates,
                sourceEssences,
                visited,
                pathHops,
                traversedNodes,
                traversedEdges);

            if (upstream is not null)
            {
                return upstream;
            }
        }

        return null;
    }

    private static bool TryGetEssenceForNode(
        string nodeId,
        int? portIndex,
        IReadOnlyDictionary<(string DeviceId, int PortIndex), SignalEssence> sourceEssences,
        out SignalEssence? essence)
    {
        if (portIndex.HasValue && sourceEssences.TryGetValue((nodeId, portIndex.Value), out var exact))
        {
            essence = exact;
            return true;
        }

        if (sourceEssences.TryGetValue((nodeId, 0), out var first))
        {
            essence = first;
            return true;
        }

        essence = null;
        return false;
    }

    private static bool MatchesLevel(string cpLevel, string targetLevel) =>
        string.Equals(
            string.IsNullOrWhiteSpace(cpLevel) ? "Video" : cpLevel.Trim(),
            targetLevel,
            StringComparison.OrdinalIgnoreCase);

    private static bool EdgeMatchesLevel(TopologyEdge edge, string level)
    {
        if (string.IsNullOrWhiteSpace(edge.Level))
        {
            return edge.SignalType != SignalType.Audio || string.Equals(level, "Audio", StringComparison.OrdinalIgnoreCase);
        }

        return string.Equals(edge.Level.Trim(), level, StringComparison.OrdinalIgnoreCase);
    }

    private static Dictionary<string, List<TopologyEdge>> BuildIncomingLookup(IReadOnlyList<TopologyEdge> edges)
    {
        var map = new Dictionary<string, List<TopologyEdge>>(StringComparer.Ordinal);
        foreach (var edge in edges)
        {
            if (!map.TryGetValue(edge.TargetDeviceId, out var list))
            {
                list = [];
                map[edge.TargetDeviceId] = list;
            }
            list.Add(edge);
        }
        return map;
    }
}
