namespace Broadcast.Core;

public sealed record TopologyBreadcrumbItem(
    string Id,
    string Name,
    TopologyViewLevel ViewLevel);

public sealed record BoundaryMismatch(
    string SubsystemNodeId,
    string? ChildTopologyId,
    string BoundaryPortId,
    string Reason);

public sealed record TopologyHierarchyReport(
    string TopologyId,
    IReadOnlyList<TopologyBreadcrumbItem> Breadcrumbs,
    IReadOnlyList<TopologySummary> Children,
    IReadOnlyList<BoundaryMismatch> BoundaryMismatches);

public static class TopologyHierarchy
{
    public static bool WouldCreateCycle(
        string topologyId,
        string? candidateParentId,
        IReadOnlyList<TopologySummary> allSummaries)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(topologyId);
        ArgumentNullException.ThrowIfNull(allSummaries);

        if (string.IsNullOrWhiteSpace(candidateParentId))
        {
            return false;
        }

        var normalizedId = topologyId.Trim();
        var current = candidateParentId.Trim();
        if (string.Equals(normalizedId, current, StringComparison.Ordinal))
        {
            return true;
        }

        var parentById = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var summary in allSummaries)
        {
            parentById[summary.Id] = summary.ParentTopologyId;
        }

        var visited = new HashSet<string>(StringComparer.Ordinal) { normalizedId };
        while (!string.IsNullOrWhiteSpace(current))
        {
            if (!visited.Add(current))
            {
                return true;
            }

            if (!parentById.TryGetValue(current, out var nextParent) || string.IsNullOrWhiteSpace(nextParent))
            {
                return false;
            }

            current = nextParent.Trim();
        }

        return false;
    }

    public static IReadOnlyList<TopologyBreadcrumbItem> BuildBreadcrumbs(
        string topologyId,
        IReadOnlyList<TopologySummary> allSummaries)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(topologyId);
        ArgumentNullException.ThrowIfNull(allSummaries);

        var byId = allSummaries.ToDictionary(s => s.Id, StringComparer.Ordinal);
        var chain = new List<TopologyBreadcrumbItem>();
        var visited = new HashSet<string>(StringComparer.Ordinal);

        string? currentId = topologyId.Trim();
        while (!string.IsNullOrWhiteSpace(currentId) && visited.Add(currentId))
        {
            if (!byId.TryGetValue(currentId, out var summary))
            {
                break;
            }

            chain.Add(new TopologyBreadcrumbItem(summary.Id, summary.Name, summary.ViewLevel));
            currentId = summary.ParentTopologyId;
        }

        chain.Reverse();
        return chain;
    }

    public static IReadOnlyList<BoundaryPortRef> ExtractBoundaryPortsFromChild(TopologyLayout childLayout)
    {
        ArgumentNullException.ThrowIfNull(childLayout);

        return childLayout.Nodes
            .Where(n => n.Kind == TopologyNodeKind.OffPageConnector)
            .Select(n =>
            {
                var attachedEdge = childLayout.Edges.FirstOrDefault(e =>
                    string.Equals(e.SourceDeviceId, n.DeviceId, StringComparison.Ordinal) ||
                    string.Equals(e.TargetDeviceId, n.DeviceId, StringComparison.Ordinal));

                return new BoundaryPortRef(
                    Id: string.IsNullOrWhiteSpace(n.LinkedBoundaryPortId) ? n.DeviceId : n.LinkedBoundaryPortId.Trim(),
                    Label: string.IsNullOrWhiteSpace(n.Label) ? n.DeviceId : n.Label.Trim(),
                    Direction: n.OffPageDirection ?? RouterPortDirection.Input,
                    SignalType: n.SignalType ?? attachedEdge?.SignalType ?? SignalType.Generic,
                    WireLabel: attachedEdge?.WireLabel,
                    OffPageNodeId: n.DeviceId,
                    TargetLabel: n.OffPageTargetLabel);
            })
            .OrderBy(p => p.Direction)
            .ThenBy(p => p.Label, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public static TopologyLayout SyncParentForChild(
        TopologyLayout parentLayout,
        TopologyLayout childLayout)
    {
        ArgumentNullException.ThrowIfNull(parentLayout);
        ArgumentNullException.ThrowIfNull(childLayout);

        var matchingSubIds = parentLayout.Nodes
            .Where(n =>
                n.Kind == TopologyNodeKind.Subsystem &&
                string.Equals(n.ChildTopologyId, childLayout.Id, StringComparison.Ordinal))
            .Select(n => n.DeviceId)
            .ToHashSet(StringComparer.Ordinal);

        if (matchingSubIds.Count == 0)
        {
            return parentLayout;
        }

        var extracted = ExtractBoundaryPortsFromChild(childLayout);
        var updatedNodes = parentLayout.Nodes
            .Select(node =>
                matchingSubIds.Contains(node.DeviceId)
                    ? node with { BoundaryPorts = extracted }
                    : node)
            .ToArray();

        var outSignals = extracted
            .Where(p => p.Direction == RouterPortDirection.Output)
            .Select(p => p.SignalType)
            .ToArray();
        var fallbackSummary = outSignals.Length > 0 ? FormatSignalSummary(outSignals) : null;

        var updatedEdges = parentLayout.Edges
            .Select(edge =>
            {
                if (!matchingSubIds.Contains(edge.SourceDeviceId))
                {
                    return edge;
                }

                if (!string.IsNullOrWhiteSpace(edge.AggregatedSummary))
                {
                    return edge;
                }

                if (fallbackSummary is null)
                {
                    return edge;
                }

                return edge with
                {
                    AggregatedCount = outSignals.Length,
                    AggregatedSummary = fallbackSummary
                };
            })
            .ToArray();

        return parentLayout with
        {
            Nodes = updatedNodes,
            Edges = updatedEdges
        };
    }

    public static TopologyLayout SyncSubsystemBoundaries(
        TopologyLayout parentLayout,
        string subsystemNodeId,
        TopologyLayout childLayout)
    {
        ArgumentNullException.ThrowIfNull(parentLayout);
        ArgumentException.ThrowIfNullOrWhiteSpace(subsystemNodeId);
        ArgumentNullException.ThrowIfNull(childLayout);

        var extracted = ExtractBoundaryPortsFromChild(childLayout);
        var updatedNodes = parentLayout.Nodes
            .Select(node =>
                string.Equals(node.DeviceId, subsystemNodeId, StringComparison.Ordinal)
                    ? node with
                    {
                        ChildTopologyId = childLayout.Id,
                        BoundaryPorts = extracted
                    }
                    : node)
            .ToArray();

        return parentLayout with { Nodes = updatedNodes };
    }

    public static IReadOnlyList<BoundaryMismatch> ValidateBoundaries(
        TopologyLayout parentLayout,
        IReadOnlyDictionary<string, TopologyLayout> childLayoutsById)
    {
        ArgumentNullException.ThrowIfNull(parentLayout);
        ArgumentNullException.ThrowIfNull(childLayoutsById);

        var mismatches = new List<BoundaryMismatch>();

        foreach (var node in parentLayout.Nodes)
        {
            if (node.Kind != TopologyNodeKind.Subsystem || string.IsNullOrWhiteSpace(node.ChildTopologyId))
            {
                continue;
            }

            if (!childLayoutsById.TryGetValue(node.ChildTopologyId, out var childLayout))
            {
                mismatches.Add(new BoundaryMismatch(
                    node.DeviceId,
                    node.ChildTopologyId,
                    node.ChildTopologyId,
                    $"Child diagram '{node.ChildTopologyId}' was not found."));
                continue;
            }

            var parentPorts = node.BoundaryPorts ?? [];
            var childOffPage = childLayout.Nodes
                .Where(n => n.Kind == TopologyNodeKind.OffPageConnector)
                .ToArray();

            var parentPortIds = parentPorts
                .Select(p => p.Id)
                .ToHashSet(StringComparer.Ordinal);

            var childLinkedIds = childOffPage
                .Where(n => !string.IsNullOrWhiteSpace(n.LinkedBoundaryPortId))
                .Select(n => n.LinkedBoundaryPortId!.Trim())
                .ToHashSet(StringComparer.Ordinal);

            foreach (var port in parentPorts)
            {
                if (!childLinkedIds.Contains(port.Id))
                {
                    mismatches.Add(new BoundaryMismatch(
                        node.DeviceId,
                        node.ChildTopologyId,
                        port.Id,
                        $"Boundary pin '{port.Label}' has no matching Off-Page Connector in '{childLayout.Name}'."));
                }
            }

            foreach (var connector in childOffPage)
            {
                if (string.IsNullOrWhiteSpace(connector.LinkedBoundaryPortId))
                {
                    mismatches.Add(new BoundaryMismatch(
                        node.DeviceId,
                        node.ChildTopologyId,
                        connector.DeviceId,
                        $"Off-Page Connector '{connector.Label ?? connector.DeviceId}' is not linked to a parent boundary pin."));
                }
                else if (!parentPortIds.Contains(connector.LinkedBoundaryPortId.Trim()))
                {
                    mismatches.Add(new BoundaryMismatch(
                        node.DeviceId,
                        node.ChildTopologyId,
                        connector.LinkedBoundaryPortId.Trim(),
                        $"Off-Page Connector '{connector.Label ?? connector.DeviceId}' references unknown parent pin '{connector.LinkedBoundaryPortId}'."));
                }
            }
        }

        return mismatches;
    }

    public static string FormatSignalSummary(IEnumerable<SignalType> signalTypes)
    {
        ArgumentNullException.ThrowIfNull(signalTypes);

        var groups = signalTypes
            .GroupBy(FormatSignalLabel)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => $"{g.Count()}x {g.Key}");

        return string.Join(", ", groups);
    }

    public static TopologyLayout BuildStitchedLayout(
        TopologyLayout targetLayout,
        IReadOnlyList<TopologyLayout> allLayouts)
    {
        ArgumentNullException.ThrowIfNull(targetLayout);
        ArgumentNullException.ThrowIfNull(allLayouts);

        var byId = new Dictionary<string, TopologyLayout>(StringComparer.Ordinal);
        foreach (var layout in allLayouts)
        {
            if (!string.IsNullOrWhiteSpace(layout.Id))
            {
                byId[layout.Id] = layout;
            }
        }

        if (!string.IsNullOrWhiteSpace(targetLayout.Id))
        {
            byId[targetLayout.Id] = targetLayout;
        }

        var included = new Dictionary<string, TopologyLayout>(StringComparer.Ordinal);
        var queue = new Queue<TopologyLayout>();
        if (!string.IsNullOrWhiteSpace(targetLayout.Id))
        {
            included[targetLayout.Id] = targetLayout;
        }
        queue.Enqueue(targetLayout);

        // Collect connected ancestors and descendants with cycle protection.
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();

            if (!string.IsNullOrWhiteSpace(current.ParentTopologyId) &&
                byId.TryGetValue(current.ParentTopologyId, out var parent) &&
                included.TryAdd(current.ParentTopologyId, parent))
            {
                queue.Enqueue(parent);
            }

            foreach (var node in current.Nodes)
            {
                if (node.Kind == TopologyNodeKind.Subsystem &&
                    !string.IsNullOrWhiteSpace(node.ChildTopologyId) &&
                    byId.TryGetValue(node.ChildTopologyId, out var child) &&
                    included.TryAdd(node.ChildTopologyId, child))
                {
                    queue.Enqueue(child);
                }
            }
        }

        var nodesById = new Dictionary<string, TopologyNodePosition>(StringComparer.Ordinal);
        foreach (var node in targetLayout.Nodes)
        {
            nodesById.TryAdd(node.DeviceId, node);
        }

        var edgesById = new Dictionary<string, TopologyEdge>(StringComparer.Ordinal);
        foreach (var edge in targetLayout.Edges)
        {
            edgesById.TryAdd(edge.Id, edge);
        }

        foreach (var layout in included.Values)
        {
            if (string.Equals(layout.Id, targetLayout.Id, StringComparison.Ordinal))
            {
                continue;
            }

            foreach (var node in layout.Nodes)
            {
                nodesById.TryAdd(node.DeviceId, node);
            }

            foreach (var edge in layout.Edges)
            {
                edgesById.TryAdd(edge.Id, edge);
            }
        }

        // Bridge parent Subsystem boundary pins <-> child OffPageConnector nodes.
        var bridgeCounter = 0;
        foreach (var parentLayout in included.Values)
        {
            foreach (var subNode in parentLayout.Nodes)
            {
                if (subNode.Kind != TopologyNodeKind.Subsystem ||
                    string.IsNullOrWhiteSpace(subNode.ChildTopologyId) ||
                    !included.TryGetValue(subNode.ChildTopologyId, out var childLayout))
                {
                    continue;
                }

                var boundaryById = (subNode.BoundaryPorts ?? [])
                    .ToDictionary(p => p.Id, StringComparer.Ordinal);

                var childInputs = childLayout.Nodes
                    .Where(n => n.Kind == TopologyNodeKind.OffPageConnector &&
                                (n.OffPageDirection ?? RouterPortDirection.Input) == RouterPortDirection.Input)
                    .ToArray();

                var childOutputs = childLayout.Nodes
                    .Where(n => n.Kind == TopologyNodeKind.OffPageConnector &&
                                n.OffPageDirection == RouterPortDirection.Output)
                    .ToArray();

                foreach (var parentEdge in parentLayout.Edges)
                {
                    if (string.Equals(parentEdge.TargetDeviceId, subNode.DeviceId, StringComparison.Ordinal))
                    {
                        var matchedIn = MatchOffPageConnector(
                            childInputs,
                            parentEdge.TargetBoundaryPortId,
                            boundaryById);
                        foreach (var opcIn in matchedIn)
                        {
                            var bridgeId = $"__bridge_in_{bridgeCounter++}_{subNode.DeviceId}_{opcIn.DeviceId}";
                            edgesById.TryAdd(bridgeId, new TopologyEdge(
                                Id: bridgeId,
                                SourceDeviceId: parentEdge.SourceDeviceId,
                                TargetDeviceId: opcIn.DeviceId,
                                SourcePortIndex: parentEdge.SourcePortIndex,
                                TargetPortIndex: null,
                                Level: parentEdge.Level,
                                Label: parentEdge.Label,
                                SignalType: parentEdge.SignalType,
                                WireLabel: parentEdge.WireLabel,
                                SourceBoundaryPortId: parentEdge.SourceBoundaryPortId));
                        }
                    }

                    if (string.Equals(parentEdge.SourceDeviceId, subNode.DeviceId, StringComparison.Ordinal))
                    {
                        var matchedOut = MatchOffPageConnector(
                            childOutputs,
                            parentEdge.SourceBoundaryPortId,
                            boundaryById);
                        foreach (var opcOut in matchedOut)
                        {
                            var bridgeId = $"__bridge_out_{bridgeCounter++}_{subNode.DeviceId}_{opcOut.DeviceId}";
                            edgesById.TryAdd(bridgeId, new TopologyEdge(
                                Id: bridgeId,
                                SourceDeviceId: opcOut.DeviceId,
                                TargetDeviceId: parentEdge.TargetDeviceId,
                                SourcePortIndex: null,
                                TargetPortIndex: parentEdge.TargetPortIndex,
                                Level: parentEdge.Level,
                                Label: parentEdge.Label,
                                SignalType: parentEdge.SignalType,
                                WireLabel: parentEdge.WireLabel,
                                TargetBoundaryPortId: parentEdge.TargetBoundaryPortId));
                        }
                    }
                }
            }
        }

        return targetLayout with
        {
            Nodes = nodesById.Values.ToArray(),
            Edges = edgesById.Values.ToArray()
        };
    }

    private static IReadOnlyList<TopologyNodePosition> MatchOffPageConnector(
        TopologyNodePosition[] candidates,
        string? boundaryPortId,
        IReadOnlyDictionary<string, BoundaryPortRef> boundaryById)
    {
        if (candidates.Length == 0)
        {
            return [];
        }

        if (!string.IsNullOrWhiteSpace(boundaryPortId))
        {
            var byPortId = candidates
                .Where(c => string.Equals(c.LinkedBoundaryPortId, boundaryPortId, StringComparison.Ordinal))
                .ToArray();
            if (byPortId.Length > 0)
            {
                return byPortId;
            }

            if (boundaryById.TryGetValue(boundaryPortId, out var portRef) &&
                !string.IsNullOrWhiteSpace(portRef.Label))
            {
                var byLabel = candidates
                    .Where(c => string.Equals(c.Label?.Trim(), portRef.Label.Trim(), StringComparison.OrdinalIgnoreCase))
                    .ToArray();
                if (byLabel.Length > 0)
                {
                    return byLabel;
                }
            }
        }

        return candidates.Length == 1 ? candidates : [];
    }

    private static string FormatSignalLabel(SignalType signalType) => signalType switch
    {
        SignalType.Sdi => "HD-SDI",
        SignalType.Hdmi => "HDMI",
        SignalType.St2110 => "ST 2110",
        SignalType.Audio => "Audio",
        SignalType.AudioAnalog => "Audio Analog",
        SignalType.AudioAes => "AES",
        SignalType.AudioDante => "Dante",
        SignalType.Control => "Control",
        SignalType.Ethernet => "Ethernet",
        SignalType.Rf => "RF",
        SignalType.Tally => "Tally",
        SignalType.Reference => "Ref/Sync",
        SignalType.Power => "Power",
        _ => "Generic"
    };
}
