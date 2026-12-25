namespace Broadcast.Core;

public enum DrcSeverity
{
    Info = 0,
    Warning = 1,
    Error = 2
}

public sealed record DrcFinding(
    string RuleCode,
    DrcSeverity Severity,
    string TopologyId,
    string TopologyName,
    string Message,
    string? NodeId = null,
    string? EdgeId = null,
    string? Suggestion = null);

public sealed record TopologyDrcReport(
    int ErrorCount,
    int WarningCount,
    int InfoCount,
    IReadOnlyList<DrcFinding> Findings,
    DateTimeOffset GeneratedAt);

public static class TopologyDrcAnalyzer
{
    public static TopologyDrcReport Analyze(
        IReadOnlyList<TopologyLayout> layouts,
        IReadOnlyDictionary<string, DeviceBlueprint> blueprintsByDevice,
        DateTimeOffset? timestamp = null)
    {
        ArgumentNullException.ThrowIfNull(layouts);
        ArgumentNullException.ThrowIfNull(blueprintsByDevice);

        var findings = new List<DrcFinding>();
        var layoutsById = new Dictionary<string, TopologyLayout>(StringComparer.Ordinal);
        foreach (var layout in layouts)
        {
            if (!string.IsNullOrWhiteSpace(layout.Id))
            {
                layoutsById[layout.Id] = layout;
            }
        }

        // 1. Hierarchical boundary mismatches across all sheets.
        foreach (var layout in layouts)
        {
            var topoId = layout.Id ?? "default";
            var topoName = string.IsNullOrWhiteSpace(layout.Name) ? topoId : layout.Name!;
            var mismatches = TopologyHierarchy.ValidateBoundaries(layout, layoutsById);
            foreach (var m in mismatches)
            {
                findings.Add(new DrcFinding(
                    RuleCode: "BOUNDARY_MISMATCH",
                    Severity: DrcSeverity.Warning,
                    TopologyId: topoId,
                    TopologyName: topoName,
                    Message: m.Reason,
                    NodeId: m.SubsystemNodeId,
                    Suggestion: "Sincroniza fronteras o revisa los conectores Off-Page del subdiagrama."));
            }
        }

        // 2. Per-sheet link compatibility, sync loops, and critical NC ports.
        foreach (var layout in layouts)
        {
            var topoId = layout.Id ?? "default";
            var topoName = string.IsNullOrWhiteSpace(layout.Name) ? topoId : layout.Name!;

            AnalyzeEdgesCompatibility(layout, topoId, topoName, blueprintsByDevice, findings);
            AnalyzeReferenceSync(layout, topoId, topoName, blueprintsByDevice, findings);
            AnalyzeCriticalNcPorts(layout, topoId, topoName, blueprintsByDevice, findings);
        }

        var ordered = findings
            .OrderByDescending(f => f.Severity)
            .ThenBy(f => f.TopologyName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(f => f.RuleCode, StringComparer.Ordinal)
            .ToArray();

        return new TopologyDrcReport(
            ErrorCount: ordered.Count(f => f.Severity == DrcSeverity.Error),
            WarningCount: ordered.Count(f => f.Severity == DrcSeverity.Warning),
            InfoCount: ordered.Count(f => f.Severity == DrcSeverity.Info),
            Findings: ordered,
            GeneratedAt: timestamp ?? DateTimeOffset.UtcNow);
    }

    private static void AnalyzeEdgesCompatibility(
        TopologyLayout layout,
        string topoId,
        string topoName,
        IReadOnlyDictionary<string, DeviceBlueprint> blueprintsByDevice,
        List<DrcFinding> findings)
    {
        foreach (var edge in layout.Edges)
        {
            if (!edge.SourcePortIndex.HasValue && !edge.TargetPortIndex.HasValue)
            {
                continue;
            }

            PortBlueprint? srcPort = null;
            if (edge.SourcePortIndex.HasValue &&
                blueprintsByDevice.TryGetValue(edge.SourceDeviceId, out var srcBp) &&
                srcBp.Ports is not null)
            {
                srcPort = srcBp.Ports.FirstOrDefault(p =>
                    p.Direction == RouterPortDirection.Output && p.Index == edge.SourcePortIndex.Value);
            }

            PortBlueprint? dstPort = null;
            if (edge.TargetPortIndex.HasValue &&
                blueprintsByDevice.TryGetValue(edge.TargetDeviceId, out var dstBp) &&
                dstBp.Ports is not null)
            {
                dstPort = dstBp.Ports.FirstOrDefault(p =>
                    p.Direction == RouterPortDirection.Input && p.Index == edge.TargetPortIndex.Value);
            }

            if (srcPort is null || dstPort is null)
            {
                continue;
            }

            var result = PortCompatibilityValidator.Validate(srcPort, dstPort);
            if (!result.IsCompatible)
            {
                findings.Add(new DrcFinding(
                    RuleCode: "INCOMPATIBLE_LINK",
                    Severity: string.Equals(result.Severity, "Warning", StringComparison.OrdinalIgnoreCase)
                        ? DrcSeverity.Warning
                        : DrcSeverity.Error,
                    TopologyId: topoId,
                    TopologyName: topoName,
                    Message: result.WarningMessage ?? $"Enlace incompatible {edge.SourceDeviceId} → {edge.TargetDeviceId}.",
                    EdgeId: edge.Id,
                    Suggestion: result.Suggestion));
            }
        }
    }

    private static void AnalyzeReferenceSync(
        TopologyLayout layout,
        string topoId,
        string topoName,
        IReadOnlyDictionary<string, DeviceBlueprint> blueprintsByDevice,
        List<DrcFinding> findings)
    {
        var refEdges = layout.Edges
            .Where(e => e.SignalType == SignalType.Reference)
            .ToArray();
        if (refEdges.Length == 0)
        {
            return;
        }

        var adj = new Dictionary<string, List<TopologyEdge>>(StringComparer.Ordinal);
        var incomingCount = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var e in refEdges)
        {
            if (!adj.TryGetValue(e.SourceDeviceId, out var list))
            {
                list = [];
                adj[e.SourceDeviceId] = list;
            }
            list.Add(e);
            incomingCount[e.TargetDeviceId] = incomingCount.GetValueOrDefault(e.TargetDeviceId) + 1;
            incomingCount.TryAdd(e.SourceDeviceId, incomingCount.GetValueOrDefault(e.SourceDeviceId));
        }

        // Cycle detection (DFS)
        var state = new Dictionary<string, int>(StringComparer.Ordinal); // 0=unvisited, 1=visiting, 2=done
        foreach (var nodeId in adj.Keys)
        {
            if (state.GetValueOrDefault(nodeId) != 0) continue;
            if (HasSyncCycle(nodeId, adj, state, out var loopEdge))
            {
                findings.Add(new DrcFinding(
                    RuleCode: "SYNC_LOOP",
                    Severity: DrcSeverity.Error,
                    TopologyId: topoId,
                    TopologyName: topoName,
                    Message: $"Bucle de sincronismo (Genlock/PTP) detectado en '{loopEdge?.SourceDeviceId} → {loopEdge?.TargetDeviceId}'.",
                    NodeId: loopEdge?.SourceDeviceId,
                    EdgeId: loopEdge?.Id,
                    Suggestion: "Elimina el retorno de sincronismo para mantener una topología en árbol desde un único SPG/PTP."));
            }
        }

        // Verify roots with outgoing Reference edges are valid sync sources when blueprint is known.
        foreach (var (nodeId, inDeg) in incomingCount)
        {
            if (inDeg > 0 || !adj.ContainsKey(nodeId)) continue;
            if (blueprintsByDevice.TryGetValue(nodeId, out var bp))
            {
                var hasSyncOutput = bp.Ports?.Any(p =>
                    p.Direction == RouterPortDirection.Output &&
                    PortCompatibilityValidator.GetAcceptedMediaTypes(p)
                        .Any(m => m is PortMediaType.Genlock or PortMediaType.Ptp)) ?? false;
                if (!hasSyncOutput)
                {
                    findings.Add(new DrcFinding(
                        RuleCode: "SYNC_NO_ROOT",
                        Severity: DrcSeverity.Warning,
                        TopologyId: topoId,
                        TopologyName: topoName,
                        Message: $"El nodo raíz de sincronismo '{bp.Name}' no declara salidas Genlock/PTP en su plantilla.",
                        NodeId: nodeId,
                        Suggestion: "Conecta la referencia desde un generador SPG / PTP Master."));
                }
            }
        }
    }

    private static bool HasSyncCycle(
        string current,
        IReadOnlyDictionary<string, List<TopologyEdge>> adj,
        Dictionary<string, int> state,
        out TopologyEdge? loopEdge)
    {
        state[current] = 1;
        if (adj.TryGetValue(current, out var edges))
        {
            foreach (var edge in edges)
            {
                var nextState = state.GetValueOrDefault(edge.TargetDeviceId);
                if (nextState == 1)
                {
                    loopEdge = edge;
                    return true;
                }
                if (nextState == 0 && HasSyncCycle(edge.TargetDeviceId, adj, state, out loopEdge))
                {
                    return true;
                }
            }
        }

        state[current] = 2;
        loopEdge = null;
        return false;
    }

    private static void AnalyzeCriticalNcPorts(
        TopologyLayout layout,
        string topoId,
        string topoName,
        IReadOnlyDictionary<string, DeviceBlueprint> blueprintsByDevice,
        List<DrcFinding> findings)
    {
        foreach (var node in layout.Nodes)
        {
            if (node.Kind != TopologyNodeKind.Device) continue;
            if (!blueprintsByDevice.TryGetValue(node.DeviceId, out var bp) || bp.Ports is null) continue;

            var connectedInputs = layout.Edges
                .Where(e => string.Equals(e.TargetDeviceId, node.DeviceId, StringComparison.Ordinal) &&
                            e.TargetPortIndex.HasValue)
                .Select(e => e.TargetPortIndex!.Value)
                .ToHashSet();

            foreach (var port in bp.Ports)
            {
                if (port.Direction != RouterPortDirection.Input) continue;
                var isCritical = port.MediaType is PortMediaType.AcPower or PortMediaType.Genlock or PortMediaType.Ptp;
                if (!isCritical || connectedInputs.Contains(port.Index)) continue;

                findings.Add(new DrcFinding(
                    RuleCode: "CRITICAL_NC_PORT",
                    Severity: DrcSeverity.Info,
                    TopologyId: topoId,
                    TopologyName: topoName,
                    Message: $"Puerto crítico '{port.Label}' ({port.MediaType}) sin conectar (NC) en '{node.Label ?? node.DeviceId}'.",
                    NodeId: node.DeviceId,
                    Suggestion: "Conecta alimentación o referencia SPG/PTP si el diseño físico lo requiere."));
            }
        }
    }
}
