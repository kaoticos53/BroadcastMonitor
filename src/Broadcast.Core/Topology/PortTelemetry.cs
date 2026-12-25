using System.Globalization;

namespace Broadcast.Core;

public sealed record PortTechnicalMetric(
    string Id,
    string Name,
    string Category,
    string ValueText,
    string? Unit,
    string SourceDeviceId,
    bool IsInheritedFromUpstream,
    DateTimeOffset Timestamp,
    bool IsValid = true);

public sealed record PortTechnicalSnapshot(
    string TopologyId,
    string NodeId,
    int PortIndex,
    string Direction,
    string Level,
    ResolvedPortLabel? Label,
    PortMediaType? MediaType,
    PortHardwareStatus? HardwareStatus,
    SerialPortDirection? SerialDirection,
    SignalEssence? Essence,
    IReadOnlyList<PortTechnicalMetric> Metrics,
    IReadOnlyList<SignalTraceHop> PathHops,
    IReadOnlyList<Alarm> ActiveAlarms,
    bool IsImpacted,
    string? ImpactReason);

public static class PortTechnicalSnapshotBuilder
{
    private static readonly HashSet<string> SignalCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        "Signal",
        "Optical",
        "Audio",
        "Sync",
        "Transport"
    };

    public static PortTechnicalSnapshot Build(
        TopologyLayout layout,
        IReadOnlyDictionary<string, SignalDeviceState> deviceStates,
        IReadOnlyDictionary<(string DeviceId, int PortIndex), SignalEssence> sourceEssences,
        IReadOnlyList<PortLabelConfig> customLabels,
        IReadOnlyDictionary<string, IReadOnlyList<RouterPort>> nativePortsByDevice,
        IReadOnlyDictionary<string, IReadOnlyList<Parameter>> parametersByDevice,
        IReadOnlyDictionary<string, DeviceBlueprint>? blueprintsByDevice,
        IReadOnlyDictionary<string, RouterConfigurationSnapshot>? routerConfigsByDevice,
        string nodeId,
        int portIndex,
        RouterPortDirection direction,
        string level = "Video")
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(deviceStates);
        ArgumentNullException.ThrowIfNull(sourceEssences);
        ArgumentNullException.ThrowIfNull(customLabels);
        ArgumentNullException.ThrowIfNull(nativePortsByDevice);
        ArgumentNullException.ThrowIfNull(parametersByDevice);
        ArgumentException.ThrowIfNullOrWhiteSpace(nodeId);

        var normalizedLevel = SignalLabelResolver.NormalizeLevel(level);
        var isOutput = direction == RouterPortDirection.Output;
        var isSerialLevel = string.Equals(normalizedLevel, "Serial", StringComparison.OrdinalIgnoreCase);

        var probe = SignalEssenceResolver.ProbePoint(
            layout,
            deviceStates,
            sourceEssences,
            nodeId,
            portIndex,
            isOutputPort: isOutput,
            level: normalizedLevel);

        // Ensure the requested port is always included in label resolution even when absent from native/edge catalogs.
        var labelInputs = customLabels.Any(c =>
            string.Equals(c.DeviceId, nodeId, StringComparison.Ordinal) &&
            c.Direction == direction &&
            c.PortIndex == portIndex &&
            string.Equals(SignalLabelResolver.NormalizeLevel(c.Level), normalizedLevel, StringComparison.OrdinalIgnoreCase))
            ? customLabels
            : [.. customLabels, new PortLabelConfig(nodeId, direction, normalizedLevel, portIndex, null, PortLabelMode.Fixed)];

        var resolvedLabelsByDevice = SignalLabelResolver.ResolveTopologyPortLabels(
            layout,
            deviceStates,
            sourceEssences,
            labelInputs,
            nativePortsByDevice,
            blueprintsByDevice);

        ResolvedPortLabel? label = null;
        if (resolvedLabelsByDevice.TryGetValue(nodeId, out var devLabels))
        {
            label = devLabels.FirstOrDefault(l =>
                l.Direction == direction &&
                l.PortIndex == portIndex &&
                string.Equals(l.Level, normalizedLevel, StringComparison.OrdinalIgnoreCase));
        }

        RouterConfigurationSnapshot? routerCfg = null;
        routerConfigsByDevice?.TryGetValue(nodeId, out routerCfg);

        PortHardwareStatus? hwStatus = null;
        SerialPortDirection? serialDir = null;
        PortMediaType? mediaType = null;

        if (isSerialLevel)
        {
            mediaType = PortMediaType.Rs422;
            hwStatus = null; // RS-422 is DB9 D-Sub serial, never BNC/Optical SDI.
            if (routerCfg?.SerialPortDirections is not null &&
                routerCfg.SerialPortDirections.TryGetValue(portIndex, out var dir))
            {
                serialDir = dir;
            }
        }
        else if (string.Equals(normalizedLevel, "Video", StringComparison.OrdinalIgnoreCase))
        {
            if (routerCfg is not null)
            {
                var statusMap = isOutput ? routerCfg.VideoOutputStatuses : routerCfg.VideoInputStatuses;
                if (statusMap.TryGetValue(portIndex, out var st))
                {
                    hwStatus = st;
                }
            }

            if (hwStatus == PortHardwareStatus.Optical)
            {
                mediaType = PortMediaType.OpticalSdi;
            }
            else if (blueprintsByDevice is not null &&
                     blueprintsByDevice.TryGetValue(nodeId, out var bp) &&
                     bp.Ports is not null)
            {
                var bpPort = bp.Ports.FirstOrDefault(p =>
                    p.Direction == direction &&
                    p.Index == portIndex &&
                    !IsNonVideoMedia(p.MediaType));
                mediaType = bpPort?.MediaType;
            }
        }
        else if (string.Equals(normalizedLevel, "Monitoring", StringComparison.OrdinalIgnoreCase))
        {
            mediaType = PortMediaType.Sdi3G;
        }

        var metrics = new List<PortTechnicalMetric>();
        var seenMetricKeys = new HashSet<(string Category, string Id)>();

        // 1. Local port-bound parameters first.
        if (parametersByDevice.TryGetValue(nodeId, out var localParams))
        {
            foreach (var p in localParams)
            {
                if (p.PortIndex != portIndex) continue;
                if (p.PortDirection.HasValue && p.PortDirection.Value != direction) continue;
                AddMetric(metrics, seenMetricKeys, p, nodeId, isInherited: false);
            }
        }

        // 2. Inherit signal/physical/optical/audio/sync metrics from upstream hops if missing locally.
        var hasLocalSignalMetrics = metrics.Any(m => SignalCategories.Contains(m.Category));
        if (!hasLocalSignalMetrics)
        {
            var upstreamCandidates = new List<(string DeviceId, int? PortIndex)>();

            // Traverse hops from nearest upstream back toward the source origin.
            for (var i = probe.PathHops.Count - 1; i >= 0; i--)
            {
                var hop = probe.PathHops[i];
                if (string.Equals(hop.DeviceId, nodeId, StringComparison.Ordinal)) continue;
                upstreamCandidates.Add((hop.DeviceId, hop.OutputPortIndex ?? hop.InputPortIndex));
            }

            if (label?.TracedSourceDeviceId is not null &&
                !string.Equals(label.TracedSourceDeviceId, nodeId, StringComparison.Ordinal))
            {
                upstreamCandidates.Add((label.TracedSourceDeviceId, label.TracedSourcePortIndex));
            }

            if (probe.Essence is not null &&
                !string.Equals(probe.Essence.SourceDeviceId, nodeId, StringComparison.Ordinal))
            {
                upstreamCandidates.Add((probe.Essence.SourceDeviceId, probe.Essence.SourcePortIndex));
            }

            var visitedUpstream = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (upDeviceId, upPortIdx) in upstreamCandidates)
            {
                if (!visitedUpstream.Add(upDeviceId)) continue;
                if (!parametersByDevice.TryGetValue(upDeviceId, out var upParams)) continue;

                var addedFromThisDevice = 0;
                foreach (var p in upParams)
                {
                    var cat = string.IsNullOrWhiteSpace(p.Category) ? "General" : p.Category.Trim();
                    if (!SignalCategories.Contains(cat)) continue;

                    if (p.PortIndex.HasValue && upPortIdx.HasValue && p.PortIndex.Value != upPortIdx.Value)
                    {
                        continue;
                    }

                    if (AddMetric(metrics, seenMetricKeys, p, upDeviceId, isInherited: true))
                    {
                        addedFromThisDevice++;
                    }
                }

                if (addedFromThisDevice > 0)
                {
                    break;
                }
            }
        }

        // 3. Collect active alarms from this node (and traced source if impacted).
        var alarms = new List<Alarm>();
        var seenAlarmIds = new HashSet<string>(StringComparer.Ordinal);

        void AddDeviceAlarms(string devId)
        {
            if (!deviceStates.TryGetValue(devId, out var st) || st.Alarms is null) return;
            foreach (var alarm in st.Alarms)
            {
                if (alarm.State == AlarmState.Active && seenAlarmIds.Add(alarm.Id))
                {
                    alarms.Add(alarm);
                }
            }
        }

        AddDeviceAlarms(nodeId);
        if (probe.IsImpacted && probe.Essence?.SourceDeviceId is not null)
        {
            AddDeviceAlarms(probe.Essence.SourceDeviceId);
        }
        if (probe.IsImpacted && label?.TracedSourceDeviceId is not null)
        {
            AddDeviceAlarms(label.TracedSourceDeviceId);
        }

        var essence = probe.Essence;
        if (essence is not null && probe.IsImpacted)
        {
            essence = essence with
            {
                Presence = SignalPresence.LossOfSignal,
                SyncLocked = false
            };
        }

        return new PortTechnicalSnapshot(
            TopologyId: layout.Id,
            NodeId: nodeId,
            PortIndex: portIndex,
            Direction: isOutput ? "out" : "in",
            Level: normalizedLevel,
            Label: label,
            MediaType: mediaType,
            HardwareStatus: hwStatus,
            SerialDirection: serialDir,
            Essence: essence,
            Metrics: metrics,
            PathHops: probe.PathHops,
            ActiveAlarms: alarms,
            IsImpacted: probe.IsImpacted,
            ImpactReason: probe.ImpactReason);
    }

    private static bool AddMetric(
        List<PortTechnicalMetric> metrics,
        HashSet<(string Category, string Id)> seen,
        Parameter parameter,
        string sourceDeviceId,
        bool isInherited)
    {
        var category = string.IsNullOrWhiteSpace(parameter.Category) ? "General" : parameter.Category.Trim();
        if (!seen.Add((category.ToUpperInvariant(), parameter.Id)))
        {
            return false;
        }

        metrics.Add(new PortTechnicalMetric(
            Id: parameter.Id,
            Name: parameter.Name,
            Category: category,
            ValueText: FormatValue(parameter.Value),
            Unit: parameter.Unit,
            SourceDeviceId: sourceDeviceId,
            IsInheritedFromUpstream: isInherited,
            Timestamp: parameter.Timestamp,
            IsValid: parameter.IsValid));

        return true;
    }

    private static string FormatValue(object? value) => value switch
    {
        null => "—",
        bool b => b ? "Yes" : "No",
        double d => d.ToString("0.##", CultureInfo.InvariantCulture),
        float f => f.ToString("0.##", CultureInfo.InvariantCulture),
        decimal m => m.ToString("0.##", CultureInfo.InvariantCulture),
        IFormattable fmt => fmt.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "—"
    };

    private static bool IsNonVideoMedia(PortMediaType mediaType) =>
        mediaType is PortMediaType.AcPower
            or PortMediaType.EthernetControl
            or PortMediaType.Genlock
            or PortMediaType.Ptp
            or PortMediaType.Rs232
            or PortMediaType.Rs422
            or PortMediaType.UsbVideo;
}
