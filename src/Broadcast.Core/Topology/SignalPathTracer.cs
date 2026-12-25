namespace Broadcast.Core;

public sealed record SignalDeviceState(
    string DeviceId,
    ConnectionState ConnectionState,
    IReadOnlyList<Alarm> Alarms,
    IReadOnlyList<Crosspoint> Crosspoints);

public sealed record SignalTraceHop(
    string DeviceId,
    int? InputPortIndex,
    int? OutputPortIndex,
    string? EdgeId,
    SignalType SignalType,
    string? Level);

public sealed record SignalTraceResult(
    IReadOnlySet<string> NodeIds,
    IReadOnlySet<string> EdgeIds,
    IReadOnlyList<SignalTraceHop> UpstreamHops,
    IReadOnlyList<SignalTraceHop> DownstreamHops);

public sealed record TopologyImpactResult(
    IReadOnlySet<string> RootCauseNodeIds,
    IReadOnlySet<string> ImpactedNodeIds,
    IReadOnlySet<string> ImpactedEdgeIds);

public static class SignalPathTracer
{
    public static bool IsSignalEdge(TopologyEdge edge) =>
        edge.SignalType is not (SignalType.Control or SignalType.Power or SignalType.Reference or SignalType.Ethernet);

    public static bool IsFaultPropagatingEdge(TopologyEdge edge) =>
        edge.SignalType is not (SignalType.Control or SignalType.Ethernet);

    public static SignalTraceResult TraceNode(
        TopologyLayout layout,
        IReadOnlyDictionary<string, SignalDeviceState> deviceStates,
        string startNodeId,
        int? portIndex = null,
        bool isOutputPort = true,
        string level = "Video")
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(deviceStates);
        ArgumentException.ThrowIfNullOrWhiteSpace(startNodeId);

        var normalizedLevel = NormalizeLevel(level);
        var incoming = BuildIncomingLookup(layout.Edges);
        var outgoing = BuildOutgoingLookup(layout.Edges);

        var nodeIds = new HashSet<string>(StringComparer.Ordinal) { startNodeId };
        var edgeIds = new HashSet<string>(StringComparer.Ordinal);
        var upstreamHops = new List<SignalTraceHop>();
        var downstreamHops = new List<SignalTraceHop>();
        var visited = new HashSet<(string DeviceId, int? Port, bool IsOutput, string Level, bool IsUpstream)>();

        TraverseUpstream(
            startNodeId, portIndex, isOutputPort, normalizedLevel,
            incoming, deviceStates, visited, nodeIds, edgeIds, upstreamHops);

        TraverseDownstream(
            startNodeId, portIndex, isOutputPort, normalizedLevel,
            outgoing, deviceStates, visited, nodeIds, edgeIds, downstreamHops);

        upstreamHops.Reverse();

        return new SignalTraceResult(nodeIds, edgeIds, upstreamHops, downstreamHops);
    }

    public static SignalTraceResult TraceEdge(
        TopologyLayout layout,
        IReadOnlyDictionary<string, SignalDeviceState> deviceStates,
        string edgeId)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(deviceStates);
        ArgumentException.ThrowIfNullOrWhiteSpace(edgeId);

        var edge = layout.Edges.FirstOrDefault(e => string.Equals(e.Id, edgeId, StringComparison.Ordinal));
        if (edge is null)
        {
            return new SignalTraceResult(
                new HashSet<string>(StringComparer.Ordinal),
                new HashSet<string>(StringComparer.Ordinal),
                [],
                []);
        }

        var normalizedLevel = NormalizeLevel(edge.Level);
        var incoming = BuildIncomingLookup(layout.Edges);
        var outgoing = BuildOutgoingLookup(layout.Edges);

        var nodeIds = new HashSet<string>(StringComparer.Ordinal) { edge.SourceDeviceId, edge.TargetDeviceId };
        var edgeIds = new HashSet<string>(StringComparer.Ordinal) { edge.Id };
        var upstreamHops = new List<SignalTraceHop>();
        var downstreamHops = new List<SignalTraceHop>();
        var visited = new HashSet<(string DeviceId, int? Port, bool IsOutput, string Level, bool IsUpstream)>();

        TraverseUpstream(
            edge.SourceDeviceId, edge.SourcePortIndex, isOutputPort: true, normalizedLevel,
            incoming, deviceStates, visited, nodeIds, edgeIds, upstreamHops);

        upstreamHops.Reverse();

        downstreamHops.Add(new SignalTraceHop(
            edge.TargetDeviceId,
            edge.TargetPortIndex,
            OutputPortIndex: null,
            edge.Id,
            edge.SignalType,
            edge.Level ?? normalizedLevel));

        TraverseDownstream(
            edge.TargetDeviceId, edge.TargetPortIndex, isOutputPort: false, normalizedLevel,
            outgoing, deviceStates, visited, nodeIds, edgeIds, downstreamHops);

        return new SignalTraceResult(nodeIds, edgeIds, upstreamHops, downstreamHops);
    }

    public static TopologyImpactResult ComputeDownstreamImpact(
        TopologyLayout layout,
        IReadOnlyDictionary<string, SignalDeviceState> deviceStates)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(deviceStates);

        var outgoing = BuildOutgoingLookup(layout.Edges);
        var rootCauses = new HashSet<string>(StringComparer.Ordinal);
        var impactedNodes = new HashSet<string>(StringComparer.Ordinal);
        var impactedEdges = new HashSet<string>(StringComparer.Ordinal);

        foreach (var node in layout.Nodes)
        {
            if (node.Kind == TopologyNodeKind.Group)
            {
                continue;
            }

            if (deviceStates.TryGetValue(node.DeviceId, out var state) && IsRootCause(state))
            {
                rootCauses.Add(node.DeviceId);
            }
        }

        // Queue holds (nodeId, inputPortIndex, edgeLevel, deviceWideFailure).
        var queue = new Queue<(string NodeId, int? InputPortIndex, string? Level, bool DeviceWide)>();
        var visited = new HashSet<(string NodeId, int? InputPortIndex, string Level, bool DeviceWide)>();

        foreach (var rootId in rootCauses)
        {
            var seed = (rootId, (int?)null, string.Empty, true);
            if (visited.Add(seed))
            {
                queue.Enqueue((rootId, null, null, true));
            }
        }

        while (queue.Count > 0)
        {
            var (nodeId, inputPort, edgeLevel, deviceWide) = queue.Dequeue();

            if (!outgoing.TryGetValue(nodeId, out var outEdges))
            {
                continue;
            }

            deviceStates.TryGetValue(nodeId, out var state);
            var crosspoints = state?.Crosspoints ?? [];
            var normalizedLevel = edgeLevel is null ? null : NormalizeLevel(edgeLevel);

            foreach (var edge in outEdges)
            {
                if (!IsFaultPropagatingEdge(edge))
                {
                    continue;
                }

                var shouldPropagate = deviceWide || !IsSignalEdge(edge);
                if (!shouldPropagate)
                {
                    if (inputPort.HasValue && normalizedLevel is not null &&
                        HasCrosspointsForLevel(crosspoints, normalizedLevel))
                    {
                        var routedOutputs = crosspoints
                            .Where(cp => MatchesLevel(cp, normalizedLevel) && cp.SourceIndex == inputPort.Value)
                            .Select(cp => cp.DestinationIndex)
                            .ToHashSet();

                        shouldPropagate = edge.SourcePortIndex is null || routedOutputs.Contains(edge.SourcePortIndex.Value);
                    }
                    else
                    {
                        shouldPropagate = true;
                    }
                }

                if (!shouldPropagate)
                {
                    continue;
                }

                impactedEdges.Add(edge.Id);

                if (!rootCauses.Contains(edge.TargetDeviceId))
                {
                    impactedNodes.Add(edge.TargetDeviceId);
                }

                var nextDeviceWide = edge.SignalType is SignalType.Power or SignalType.Reference || edge.TargetPortIndex is null;
                var nextLevel = edge.Level ?? normalizedLevel;
                var visitKey = (edge.TargetDeviceId, nextDeviceWide ? null : edge.TargetPortIndex, nextLevel ?? string.Empty, nextDeviceWide);

                if (visited.Add(visitKey))
                {
                    queue.Enqueue((edge.TargetDeviceId, nextDeviceWide ? null : edge.TargetPortIndex, nextLevel, nextDeviceWide));
                }
            }
        }

        return new TopologyImpactResult(rootCauses, impactedNodes, impactedEdges);
    }

    private static void TraverseUpstream(
        string nodeId,
        int? portIndex,
        bool isOutputPort,
        string level,
        IReadOnlyDictionary<string, List<TopologyEdge>> incoming,
        IReadOnlyDictionary<string, SignalDeviceState> deviceStates,
        HashSet<(string DeviceId, int? Port, bool IsOutput, string Level, bool IsUpstream)> visited,
        HashSet<string> nodeIds,
        HashSet<string> edgeIds,
        List<SignalTraceHop> hops)
    {
        var key = (nodeId, portIndex, isOutputPort, level, true);
        if (!visited.Add(key))
        {
            return;
        }

        if (!incoming.TryGetValue(nodeId, out var edges))
        {
            return;
        }

        deviceStates.TryGetValue(nodeId, out var state);
        var crosspoints = state?.Crosspoints ?? [];
        var hasLevelCrosspoints = HasCrosspointsForLevel(crosspoints, level);

        HashSet<int>? allowedInputPorts = null;
        if (isOutputPort && hasLevelCrosspoints)
        {
            allowedInputPorts = portIndex.HasValue
                ? crosspoints
                    .Where(cp => MatchesLevel(cp, level) && cp.DestinationIndex == portIndex.Value)
                    .Select(cp => cp.SourceIndex)
                    .ToHashSet()
                : crosspoints
                    .Where(cp => MatchesLevel(cp, level))
                    .Select(cp => cp.SourceIndex)
                    .ToHashSet();
        }
        else if (!isOutputPort && portIndex.HasValue)
        {
            allowedInputPorts = [portIndex.Value];
        }

        foreach (var edge in edges)
        {
            if (!IsSignalEdge(edge) || !EdgeMatchesLevel(edge, level))
            {
                continue;
            }

            if (allowedInputPorts is not null && edge.TargetPortIndex.HasValue && !allowedInputPorts.Contains(edge.TargetPortIndex.Value))
            {
                continue;
            }

            if (isOutputPort && hasLevelCrosspoints && portIndex.HasValue && allowedInputPorts!.Count == 0)
            {
                continue;
            }

            edgeIds.Add(edge.Id);
            nodeIds.Add(edge.SourceDeviceId);
            hops.Add(new SignalTraceHop(
                edge.SourceDeviceId,
                InputPortIndex: null,
                edge.SourcePortIndex,
                edge.Id,
                edge.SignalType,
                edge.Level ?? level));

            TraverseUpstream(
                edge.SourceDeviceId,
                edge.SourcePortIndex,
                isOutputPort: true,
                level,
                incoming,
                deviceStates,
                visited,
                nodeIds,
                edgeIds,
                hops);
        }
    }

    private static void TraverseDownstream(
        string nodeId,
        int? portIndex,
        bool isOutputPort,
        string level,
        IReadOnlyDictionary<string, List<TopologyEdge>> outgoing,
        IReadOnlyDictionary<string, SignalDeviceState> deviceStates,
        HashSet<(string DeviceId, int? Port, bool IsOutput, string Level, bool IsUpstream)> visited,
        HashSet<string> nodeIds,
        HashSet<string> edgeIds,
        List<SignalTraceHop> hops)
    {
        var key = (nodeId, portIndex, isOutputPort, level, false);
        if (!visited.Add(key))
        {
            return;
        }

        if (!outgoing.TryGetValue(nodeId, out var edges))
        {
            return;
        }

        deviceStates.TryGetValue(nodeId, out var state);
        var crosspoints = state?.Crosspoints ?? [];
        var hasLevelCrosspoints = HasCrosspointsForLevel(crosspoints, level);

        HashSet<int>? allowedOutputPorts = null;
        if (!isOutputPort && hasLevelCrosspoints)
        {
            allowedOutputPorts = portIndex.HasValue
                ? crosspoints
                    .Where(cp => MatchesLevel(cp, level) && cp.SourceIndex == portIndex.Value)
                    .Select(cp => cp.DestinationIndex)
                    .ToHashSet()
                : crosspoints
                    .Where(cp => MatchesLevel(cp, level))
                    .Select(cp => cp.DestinationIndex)
                    .ToHashSet();
        }
        else if (isOutputPort && portIndex.HasValue)
        {
            allowedOutputPorts = [portIndex.Value];
        }

        foreach (var edge in edges)
        {
            if (!IsSignalEdge(edge) || !EdgeMatchesLevel(edge, level))
            {
                continue;
            }

            if (allowedOutputPorts is not null && edge.SourcePortIndex.HasValue && !allowedOutputPorts.Contains(edge.SourcePortIndex.Value))
            {
                continue;
            }

            if (!isOutputPort && hasLevelCrosspoints && portIndex.HasValue && allowedOutputPorts!.Count == 0)
            {
                continue;
            }

            edgeIds.Add(edge.Id);
            nodeIds.Add(edge.TargetDeviceId);
            hops.Add(new SignalTraceHop(
                edge.TargetDeviceId,
                edge.TargetPortIndex,
                OutputPortIndex: null,
                edge.Id,
                edge.SignalType,
                edge.Level ?? level));

            TraverseDownstream(
                edge.TargetDeviceId,
                edge.TargetPortIndex,
                isOutputPort: false,
                level,
                outgoing,
                deviceStates,
                visited,
                nodeIds,
                edgeIds,
                hops);
        }
    }

    private static bool IsRootCause(SignalDeviceState state)
    {
        if (state.ConnectionState is ConnectionState.Disconnected or ConnectionState.Faulted)
        {
            return true;
        }

        return state.Alarms.Any(a => a.State == AlarmState.Active && a.Severity == AlarmSeverity.Critical);
    }

    private static bool HasCrosspointsForLevel(IReadOnlyList<Crosspoint> crosspoints, string level) =>
        crosspoints.Any(cp => MatchesLevel(cp, level));

    private static bool MatchesLevel(Crosspoint cp, string level) =>
        string.Equals(NormalizeLevel(cp.Level), level, StringComparison.OrdinalIgnoreCase);

    private static bool EdgeMatchesLevel(TopologyEdge edge, string level)
    {
        if (string.IsNullOrWhiteSpace(edge.Level))
        {
            // Infer audio mismatch if explicitly tagged as Audio when tracing Video or vice versa.
            if (edge.SignalType == SignalType.Audio)
            {
                return string.Equals(level, "Audio", StringComparison.OrdinalIgnoreCase);
            }

            return true;
        }

        return string.Equals(edge.Level.Trim(), level, StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeLevel(string? level) =>
        string.IsNullOrWhiteSpace(level) ? "Video" : level.Trim();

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

    private static Dictionary<string, List<TopologyEdge>> BuildOutgoingLookup(IReadOnlyList<TopologyEdge> edges)
    {
        var map = new Dictionary<string, List<TopologyEdge>>(StringComparer.Ordinal);
        foreach (var edge in edges)
        {
            if (!map.TryGetValue(edge.SourceDeviceId, out var list))
            {
                list = [];
                map[edge.SourceDeviceId] = list;
            }
            list.Add(edge);
        }
        return map;
    }
}
