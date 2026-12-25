namespace Broadcast.Core;

public enum PortLabelMode
{
    Fixed = 0,
    FollowUpstream = 1
}

public sealed record PortLabelConfig(
    string DeviceId,
    RouterPortDirection Direction,
    string Level,
    int PortIndex,
    string? FixedLabel,
    PortLabelMode Mode = PortLabelMode.Fixed,
    DateTimeOffset? UpdatedAt = null);

public sealed record ResolvedPortLabel(
    string DeviceId,
    RouterPortDirection Direction,
    string Level,
    int PortIndex,
    string? FixedLabel,
    string? NativeLabel,
    string? TracedSourceLabel,
    string? TracedSourceDeviceId,
    int? TracedSourcePortIndex,
    PortLabelMode Mode,
    string EffectiveLabel,
    bool IsLostOrImpacted);

public static class SignalLabelResolver
{
    private readonly record struct PortKey(
        string DeviceId,
        RouterPortDirection Direction,
        string Level,
        int PortIndex);

    private sealed record TraceOutcome(
        string? Label,
        string? SourceDeviceId,
        int? SourcePortIndex,
        bool IsLostOrImpacted);

    public static string NormalizeLevel(string? level)
    {
        if (string.IsNullOrWhiteSpace(level)) return "Video";
        var trimmed = level.Trim();
        return trimmed.ToLowerInvariant() switch
        {
            "video" => "Video",
            "monitoring" => "Monitoring",
            "serial" => "Serial",
            "audio" => "Audio",
            _ => trimmed
        };
    }

    public static string ResolveLocalLabel(
        string? fixedLabel,
        string? nativeLabel,
        string? blueprintLabel,
        RouterPortDirection direction,
        int portIndex)
    {
        if (!string.IsNullOrWhiteSpace(fixedLabel)) return fixedLabel.Trim();
        if (!string.IsNullOrWhiteSpace(nativeLabel)) return nativeLabel.Trim();
        if (!string.IsNullOrWhiteSpace(blueprintLabel)) return blueprintLabel.Trim();
        var prefix = direction == RouterPortDirection.Input ? "IN" : "OUT";
        return $"{prefix} {portIndex + 1}";
    }

    public static IReadOnlyDictionary<string, IReadOnlyList<ResolvedPortLabel>> ResolveTopologyPortLabels(
        TopologyLayout layout,
        IReadOnlyDictionary<string, SignalDeviceState> deviceStates,
        IReadOnlyDictionary<(string DeviceId, int PortIndex), SignalEssence> sourceEssences,
        IReadOnlyList<PortLabelConfig> customLabels,
        IReadOnlyDictionary<string, IReadOnlyList<RouterPort>> nativePortsByDevice,
        IReadOnlyDictionary<string, DeviceBlueprint>? blueprintsByDevice = null)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(deviceStates);
        ArgumentNullException.ThrowIfNull(sourceEssences);
        ArgumentNullException.ThrowIfNull(customLabels);
        ArgumentNullException.ThrowIfNull(nativePortsByDevice);

        var impact = SignalPathTracer.ComputeDownstreamImpact(layout, deviceStates);
        var incoming = BuildIncomingLookup(layout.Edges);
        var nodesById = layout.Nodes.ToDictionary(n => n.DeviceId, StringComparer.Ordinal);

        var customByKey = new Dictionary<PortKey, PortLabelConfig>();
        foreach (var cfg in customLabels)
        {
            customByKey[MakeKey(cfg.DeviceId, cfg.Direction, cfg.Level, cfg.PortIndex)] = cfg;
        }

        var nativeByKey = new Dictionary<PortKey, string>();
        foreach (var (deviceId, ports) in nativePortsByDevice)
        {
            foreach (var port in ports)
            {
                nativeByKey[MakeKey(deviceId, port.Direction, NormalizeLevel(port.Level), port.Index)] = port.Label;
            }
        }

        var blueprintByKey = new Dictionary<PortKey, string>();
        var candidateKeys = new HashSet<PortKey>();

        foreach (var key in customByKey.Keys) candidateKeys.Add(key);
        foreach (var key in nativeByKey.Keys) candidateKeys.Add(key);
        foreach (var (srcDeviceId, srcPortIndex) in sourceEssences.Keys)
        {
            candidateKeys.Add(MakeKey(srcDeviceId, RouterPortDirection.Output, "Video", srcPortIndex));
        }

        if (blueprintsByDevice is not null)
        {
            foreach (var (deviceId, bp) in blueprintsByDevice)
            {
                if (bp.Ports is null) continue;
                foreach (var port in bp.Ports)
                {
                    if (IsNonSignalMedia(port.MediaType)) continue;
                    var key = MakeKey(deviceId, port.Direction, "Video", port.Index);
                    blueprintByKey[key] = port.Label;
                    candidateKeys.Add(key);
                }
            }
        }

        foreach (var edge in layout.Edges)
        {
            if (!SignalPathTracer.IsSignalEdge(edge)) continue;
            var level = NormalizeLevel(edge.Level ?? (edge.SignalType == SignalType.Audio ? "Audio" : "Video"));
            if (edge.SourcePortIndex.HasValue)
            {
                candidateKeys.Add(MakeKey(edge.SourceDeviceId, RouterPortDirection.Output, level, edge.SourcePortIndex.Value));
            }
            if (edge.TargetPortIndex.HasValue)
            {
                candidateKeys.Add(MakeKey(edge.TargetDeviceId, RouterPortDirection.Input, level, edge.TargetPortIndex.Value));
            }
        }

        var resolvedByDevice = new Dictionary<string, List<ResolvedPortLabel>>(StringComparer.Ordinal);

        foreach (var key in candidateKeys
                     .OrderBy(k => k.DeviceId, StringComparer.Ordinal)
                     .ThenBy(k => k.Level, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(k => k.Direction)
                     .ThenBy(k => k.PortIndex))
        {
            customByKey.TryGetValue(key, out var customCfg);
            nativeByKey.TryGetValue(key, out var nativeLabel);
            blueprintByKey.TryGetValue(key, out var bpLabel);

            var mode = customCfg?.Mode ?? PortLabelMode.Fixed;
            var localLabel = ResolveLocalLabel(customCfg?.FixedLabel, nativeLabel, bpLabel, key.Direction, key.PortIndex);

            var trace = TraceUpstreamOrigin(
                key.DeviceId,
                key.Direction,
                key.Level,
                key.PortIndex,
                incoming,
                nodesById,
                deviceStates,
                sourceEssences,
                customByKey,
                nativeByKey,
                blueprintByKey,
                impact);

            var isLost = trace.IsLostOrImpacted ||
                         impact.RootCauseNodeIds.Contains(key.DeviceId) ||
                         impact.ImpactedNodeIds.Contains(key.DeviceId);

            var effectiveLabel = mode == PortLabelMode.FollowUpstream
                ? (isLost || trace.Label is null ? "Sin señal" : trace.Label)
                : localLabel;

            var resolved = new ResolvedPortLabel(
                DeviceId: key.DeviceId,
                Direction: key.Direction,
                Level: key.Level,
                PortIndex: key.PortIndex,
                FixedLabel: string.IsNullOrWhiteSpace(customCfg?.FixedLabel) ? null : customCfg!.FixedLabel!.Trim(),
                NativeLabel: nativeLabel,
                TracedSourceLabel: trace.Label,
                TracedSourceDeviceId: trace.SourceDeviceId,
                TracedSourcePortIndex: trace.SourcePortIndex,
                Mode: mode,
                EffectiveLabel: effectiveLabel,
                IsLostOrImpacted: isLost);

            if (!resolvedByDevice.TryGetValue(key.DeviceId, out var list))
            {
                list = [];
                resolvedByDevice[key.DeviceId] = list;
            }
            list.Add(resolved);
        }

        return resolvedByDevice.ToDictionary(
            kvp => kvp.Key,
            kvp => (IReadOnlyList<ResolvedPortLabel>)kvp.Value,
            StringComparer.Ordinal);
    }

    private static TraceOutcome TraceUpstreamOrigin(
        string deviceId,
        RouterPortDirection direction,
        string level,
        int portIndex,
        IReadOnlyDictionary<string, List<TopologyEdge>> incoming,
        IReadOnlyDictionary<string, TopologyNodePosition> nodesById,
        IReadOnlyDictionary<string, SignalDeviceState> deviceStates,
        IReadOnlyDictionary<(string DeviceId, int PortIndex), SignalEssence> sourceEssences,
        IReadOnlyDictionary<PortKey, PortLabelConfig> customByKey,
        IReadOnlyDictionary<PortKey, string> nativeByKey,
        IReadOnlyDictionary<PortKey, string> blueprintByKey,
        TopologyImpactResult impact)
    {
        var visited = new HashSet<(string DeviceId, RouterPortDirection Direction, string Level, int PortIndex)>();
        var origin = TraceRecursive(
            deviceId,
            direction,
            level,
            portIndex,
            isOriginCall: true,
            incoming,
            nodesById,
            deviceStates,
            sourceEssences,
            customByKey,
            nativeByKey,
            blueprintByKey,
            impact,
            visited);

        return origin ?? new TraceOutcome(null, null, null, false);
    }

    private static TraceOutcome? TraceRecursive(
        string deviceId,
        RouterPortDirection direction,
        string level,
        int portIndex,
        bool isOriginCall,
        IReadOnlyDictionary<string, List<TopologyEdge>> incoming,
        IReadOnlyDictionary<string, TopologyNodePosition> nodesById,
        IReadOnlyDictionary<string, SignalDeviceState> deviceStates,
        IReadOnlyDictionary<(string DeviceId, int PortIndex), SignalEssence> sourceEssences,
        IReadOnlyDictionary<PortKey, PortLabelConfig> customByKey,
        IReadOnlyDictionary<PortKey, string> nativeByKey,
        IReadOnlyDictionary<PortKey, string> blueprintByKey,
        TopologyImpactResult impact,
        HashSet<(string DeviceId, RouterPortDirection Direction, string Level, int PortIndex)> visited)
    {
        if (!visited.Add((deviceId, direction, level.ToUpperInvariant(), portIndex)))
        {
            return null;
        }

        var nodeImpacted = impact.RootCauseNodeIds.Contains(deviceId) ||
                           impact.ImpactedNodeIds.Contains(deviceId);

        // Originating signal source output (SimulatedSignalSource or VirtualSource).
        if (direction == RouterPortDirection.Output)
        {
            var hasEssence = sourceEssences.TryGetValue((deviceId, portIndex), out var directEssence);
            var isVirtualSource = nodesById.TryGetValue(deviceId, out var nodeMeta) &&
                                  nodeMeta.Kind == TopologyNodeKind.VirtualSource;
            if (hasEssence || isVirtualSource)
            {
                var srcOriginLabel = ResolveOriginLabel(
                    deviceId,
                    direction,
                    level,
                    portIndex,
                    nodesById,
                    sourceEssences,
                    customByKey,
                    nativeByKey,
                    blueprintByKey,
                    out var srcEssenceLost);
                var lost = nodeImpacted || srcEssenceLost ||
                           (directEssence is not null && (directEssence.Presence == SignalPresence.LossOfSignal || !directEssence.SyncLocked));
                return new TraceOutcome(lost ? null : srcOriginLabel, deviceId, portIndex, lost);
            }
        }

        // If we are on a router Output port and crosspoints exist on this level, follow the active crosspoint first.
        if (direction == RouterPortDirection.Output)
        {
            deviceStates.TryGetValue(deviceId, out var state);
            var crosspoints = state?.Crosspoints ?? [];
            var hasLevelCrosspoints = crosspoints.Any(cp => MatchesLevel(cp.Level, level));

            if (hasLevelCrosspoints)
            {
                var routed = crosspoints.FirstOrDefault(cp =>
                    MatchesLevel(cp.Level, level) && cp.DestinationIndex == portIndex);
                if (routed is null)
                {
                    return new TraceOutcome(null, null, null, nodeImpacted);
                }

                // Follow into the routed input on this router (using Video level if Monitoring output routes Video inputs).
                var inputLevel = string.Equals(level, "Monitoring", StringComparison.OrdinalIgnoreCase) &&
                                 !nativeByKey.ContainsKey(MakeKey(deviceId, RouterPortDirection.Input, "Monitoring", routed.SourceIndex))
                    ? "Video"
                    : level;

                var fromInput = TraceRecursive(
                    deviceId,
                    RouterPortDirection.Input,
                    inputLevel,
                    routed.SourceIndex,
                    isOriginCall: false,
                    incoming,
                    nodesById,
                    deviceStates,
                    sourceEssences,
                    customByKey,
                    nativeByKey,
                    blueprintByKey,
                    impact,
                    visited);

                if (fromInput is not null)
                {
                    return fromInput with { IsLostOrImpacted = fromInput.IsLostOrImpacted || nodeImpacted };
                }

                // Connected-only tracing: an unconnected router input carries NO arriving signal.
                return new TraceOutcome(null, null, null, nodeImpacted);
            }
        }

        // Follow incoming signal edge when on an Input port (or non-router Output pass-through).
        if (incoming.TryGetValue(deviceId, out var inEdges))
        {
            var matchingEdges = inEdges
                .Where(e => SignalPathTracer.IsSignalEdge(e) && EdgeMatchesLevel(e, level))
                .Where(e =>
                    direction != RouterPortDirection.Input ||
                    !e.TargetPortIndex.HasValue ||
                    e.TargetPortIndex.Value == portIndex)
                .OrderByDescending(e => e.TargetPortIndex.HasValue && e.TargetPortIndex.Value == portIndex)
                .ThenBy(e => e.Id, StringComparer.Ordinal)
                .ToArray();

            foreach (var edge in matchingEdges)
            {
                var edgeImpacted = impact.ImpactedEdgeIds.Contains(edge.Id);
                var srcPort = edge.SourcePortIndex ?? 0;

                var upstream = TraceRecursive(
                    edge.SourceDeviceId,
                    RouterPortDirection.Output,
                    level,
                    srcPort,
                    isOriginCall: false,
                    incoming,
                    nodesById,
                    deviceStates,
                    sourceEssences,
                    customByKey,
                    nativeByKey,
                    blueprintByKey,
                    impact,
                    visited);

                if (upstream is not null)
                {
                    if (upstream.Label is not null)
                    {
                        return upstream with
                        {
                            IsLostOrImpacted = upstream.IsLostOrImpacted || edgeImpacted || nodeImpacted
                        };
                    }

                    // If upstream returned null label (e.g. unrouted router output), preserve impact info.
                    return upstream with
                    {
                        IsLostOrImpacted = upstream.IsLostOrImpacted || edgeImpacted || nodeImpacted
                    };
                }
            }
        }

        // An unconnected Input port (or starting call without upstream source) carries NO signal.
        if (isOriginCall || direction == RouterPortDirection.Input)
        {
            return null;
        }

        // Only consider non-router Output ports with no incoming edges as origins if they are actually emitting from a device.
        // Wait: preserve fallback for plain camera/device Output ports connected via topology edge (e.g. cam-1 Output 0 -> vh-a Input 2).
        var originLabel = ResolveOriginLabel(
            deviceId,
            direction,
            level,
            portIndex,
            nodesById,
            sourceEssences,
            customByKey,
            nativeByKey,
            blueprintByKey,
            out var essenceLost);

        return new TraceOutcome(
            originLabel,
            deviceId,
            portIndex,
            nodeImpacted || essenceLost);
    }

    private static string ResolveOriginLabel(
        string deviceId,
        RouterPortDirection direction,
        string level,
        int portIndex,
        IReadOnlyDictionary<string, TopologyNodePosition> nodesById,
        IReadOnlyDictionary<(string DeviceId, int PortIndex), SignalEssence> sourceEssences,
        IReadOnlyDictionary<PortKey, PortLabelConfig> customByKey,
        IReadOnlyDictionary<PortKey, string> nativeByKey,
        IReadOnlyDictionary<PortKey, string> blueprintByKey,
        out bool essenceLost)
    {
        var key = MakeKey(deviceId, direction, level, portIndex);
        essenceLost = false;

        if (sourceEssences.TryGetValue((deviceId, portIndex), out var essence))
        {
            essenceLost = essence.Presence == SignalPresence.LossOfSignal || !essence.SyncLocked;
        }

        if (customByKey.TryGetValue(key, out var cfg) && !string.IsNullOrWhiteSpace(cfg.FixedLabel))
        {
            return cfg.FixedLabel.Trim();
        }

        if (essence is not null && !string.IsNullOrWhiteSpace(essence.SignalName))
        {
            return essence.SignalName.Trim();
        }

        if (nativeByKey.TryGetValue(key, out var nativeLabel) && !string.IsNullOrWhiteSpace(nativeLabel))
        {
            return nativeLabel.Trim();
        }

        if (blueprintByKey.TryGetValue(key, out var bpLabel) && !string.IsNullOrWhiteSpace(bpLabel))
        {
            return bpLabel.Trim();
        }

        if (nodesById.TryGetValue(deviceId, out var nodeMeta) && !string.IsNullOrWhiteSpace(nodeMeta.Label))
        {
            return nodeMeta.Label.Trim();
        }

        var prefix = direction == RouterPortDirection.Input ? "IN" : "OUT";
        return $"{deviceId} {prefix} {portIndex + 1}";
    }

    private static PortKey MakeKey(string deviceId, RouterPortDirection direction, string level, int portIndex) =>
        new(deviceId, direction, NormalizeLevel(level), portIndex);

    private static bool IsNonSignalMedia(PortMediaType mediaType) =>
        mediaType is PortMediaType.AcPower
            or PortMediaType.EthernetControl
            or PortMediaType.Genlock
            or PortMediaType.Ptp
            or PortMediaType.Rs232
            or PortMediaType.Rs422;

    private static bool MatchesLevel(string? cpLevel, string targetLevel) =>
        string.Equals(NormalizeLevel(cpLevel), NormalizeLevel(targetLevel), StringComparison.OrdinalIgnoreCase);

    private static bool EdgeMatchesLevel(TopologyEdge edge, string level)
    {
        if (string.IsNullOrWhiteSpace(edge.Level))
        {
            return edge.SignalType != SignalType.Audio ||
                   string.Equals(level, "Audio", StringComparison.OrdinalIgnoreCase);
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
