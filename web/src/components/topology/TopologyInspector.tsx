import { useEffect, useMemo, useState } from 'react';
import type {
  Alarm,
  Crosspoint,
  DeviceBlueprint,
  DeviceSummary,
  PortCompatibilityResult,
  RouterConfigurationSnapshot,
  RouterPort,
  RouterPortDirection,
  SetSignalStateRequest,
  SignalPresence,
  SignalProbeResult,
  SignalType,
  TopologyEdge,
  TopologyNodeKind,
  TopologyNodePosition,
  TopologySummary,
  UmdUpdate,
} from '../../types/broadcast';
import { SIGNAL_TYPES, getSignalTypeStyle } from '../../utils/topologyLayout';
import type { SignalTraceViewResult } from '../../utils/signalPath';
import {
  formatPortMediaLabel,
  getAllowedProtocolsForEdge,
  getCompatibleSignalTypesForPorts,
} from '../../utils/portMedia';

interface TopologyInspectorProps {
  selectedNode: TopologyNodePosition | null;
  selectedEdge: TopologyEdge | null;
  devicesById: Map<string, DeviceSummary>;
  blueprintsByDeviceId: Map<string, DeviceBlueprint>;
  linkValidation: PortCompatibilityResult | null;
  probeResult: SignalProbeResult | null;
  alarmsByDevice: Map<string, Alarm[]>;
  portsByDevice: Record<string, RouterPort[]>;
  crosspointsByDevice: Record<string, Crosspoint[]>;
  talliesByDevice: Record<string, UmdUpdate[]>;
  routerConfigsByDevice?: Record<string, RouterConfigurationSnapshot>;
  nodeLabelsById: Map<string, string>;
  roomOptions?: { id: string; label: string }[];
  topologies?: TopologySummary[];
  activeTrace: SignalTraceViewResult | null;
  canEdit: boolean;
  canOperate: boolean;
  onUpdateEdge: (edgeId: string, patch: Partial<TopologyEdge>) => void;
  onRemoveEdge: (edgeId: string) => void;
  onUpdateDeviceNodeMeta?: (deviceId: string, patch: Partial<TopologyNodePosition>) => void;
  onUpdateVirtualNode: (deviceId: string, patch: Partial<TopologyNodePosition>) => void;
  onRemoveVirtualNode: (deviceId: string) => void;
  onDrillDown?: (childTopologyId: string, subsystemNodeId?: string) => void;
  onCreateSubdiagram?: (nodeId: string, suggestedTitle: string) => void;
  onSyncBoundaries?: () => void;
  onTraceNode: (nodeId: string, portIndex?: number | null, isOutputPort?: boolean, level?: string) => void;
  onTraceEdge: (edgeId: string) => void;
  onClearTrace: () => void;
  onInspectDevice: (deviceId: string) => void;
  onDeleteDevice?: (deviceId: string) => Promise<void>;
  onOpenVideohubSetup?: (deviceId: string) => void;
  onOpenSimulatorBench?: (deviceId: string) => void;
  onQuickRoute?: (
    deviceId: string,
    destinationIndex: number,
    sourceIndex: number,
    level: string,
  ) => Promise<void>;
  onQuickToggleLock?: (
    deviceId: string,
    destinationIndex: number,
    isLocked: boolean,
    level: string,
  ) => Promise<void>;
  onSetSignalState?: (deviceId: string, payload: SetSignalStateRequest) => Promise<void>;
}

const PRESENCE_BADGES: Record<SignalPresence, { label: string; cls: string }> = {
  Present: { label: 'LIVE', cls: 'presence-pill-present' },
  Bars: { label: 'BARS', cls: 'presence-pill-bars' },
  Black: { label: 'BLACK', cls: 'presence-pill-black' },
  LossOfSignal: { label: 'LOS', cls: 'presence-pill-los' },
  Degraded: { label: 'DEGRADED', cls: 'presence-pill-degraded' },
};

export function TopologyInspector({
  selectedNode,
  selectedEdge,
  devicesById,
  blueprintsByDeviceId,
  linkValidation,
  probeResult,
  alarmsByDevice,
  portsByDevice,
  crosspointsByDevice,
  talliesByDevice,
  routerConfigsByDevice,
  nodeLabelsById,
  roomOptions = [],
  topologies = [],
  activeTrace,
  canEdit,
  canOperate,
  onUpdateEdge,
  onRemoveEdge,
  onUpdateDeviceNodeMeta,
  onUpdateVirtualNode,
  onRemoveVirtualNode,
  onDrillDown,
  onCreateSubdiagram,
  onSyncBoundaries,
  onTraceNode,
  onTraceEdge,
  onClearTrace,
  onInspectDevice,
  onDeleteDevice,
  onOpenVideohubSetup,
  onOpenSimulatorBench,
  onQuickRoute,
  onQuickToggleLock,
  onSetSignalState,
}: TopologyInspectorProps) {
  const [routeLevel, setRouteLevel] = useState('Video');
  const [routeDest, setRouteDest] = useState<number>(0);
  const [routeSrc, setRouteSrc] = useState<number>(0);
  const [opBusy, setOpBusy] = useState(false);
  const [opError, setOpError] = useState<string | null>(null);
  const [opMessage, setOpMessage] = useState<string | null>(null);

  const selectedDevice =
    selectedNode && (selectedNode.kind ?? 'Device') === 'Device'
      ? devicesById.get(selectedNode.deviceId) ?? null
      : null;

  const routerInputs = useMemo(() => {
    if (!selectedDevice) return [];
    return (portsByDevice[selectedDevice.id] ?? [])
      .filter((p) => p.direction === 'Input')
      .sort((a, b) => a.index - b.index);
  }, [portsByDevice, selectedDevice]);

  const routerOutputs = useMemo(() => {
    if (!selectedDevice) return [];
    return (portsByDevice[selectedDevice.id] ?? [])
      .filter((p) => p.direction === 'Output')
      .sort((a, b) => a.index - b.index);
  }, [portsByDevice, selectedDevice]);

  const activeLevels = useMemo(() => {
    if (!selectedDevice) return ['Video'];
    const set = new Set<string>();
    for (const cp of crosspointsByDevice[selectedDevice.id] ?? []) {
      if (cp.level) set.add(cp.level);
    }
    if (set.size === 0) set.add('Video');
    return Array.from(set);
  }, [crosspointsByDevice, selectedDevice]);

  useEffect(() => {
    setOpError(null);
    setOpMessage(null);
    if (routerOutputs.length > 0) {
      setRouteDest(routerOutputs[0].index);
    } else {
      setRouteDest(0);
    }
    if (routerInputs.length > 0) {
      setRouteSrc(routerInputs[0].index);
    } else {
      setRouteSrc(0);
    }
    setRouteLevel(activeLevels[0] ?? 'Video');
  }, [selectedDevice?.id, routerInputs, routerOutputs, activeLevels]);

  const selectedOutputCrosspoint = useMemo(() => {
    if (!selectedDevice) return null;
    return (crosspointsByDevice[selectedDevice.id] ?? []).find(
      (cp) =>
        cp.destinationIndex === routeDest &&
        cp.level.toLowerCase() === routeLevel.toLowerCase(),
    ) ?? null;
  }, [crosspointsByDevice, selectedDevice, routeDest, routeLevel]);

  const handleQuickTake = async () => {
    if (!selectedDevice || !onQuickRoute) return;
    setOpBusy(true);
    setOpError(null);
    setOpMessage(null);
    try {
      await onQuickRoute(selectedDevice.id, routeDest, routeSrc, routeLevel);
      setOpMessage(`Routed Out ${routeDest} ← In ${routeSrc} (${routeLevel})`);
    } catch (err) {
      setOpError(err instanceof Error ? err.message : String(err));
    } finally {
      setOpBusy(false);
    }
  };

  const handleToggleLock = async () => {
    if (!selectedDevice || !onQuickToggleLock || !selectedOutputCrosspoint) return;
    setOpBusy(true);
    setOpError(null);
    setOpMessage(null);
    try {
      const nextLock = !selectedOutputCrosspoint.isLocked;
      await onQuickToggleLock(selectedDevice.id, routeDest, nextLock, routeLevel);
      setOpMessage(`Output ${routeDest} ${nextLock ? 'locked' : 'unlocked'}`);
    } catch (err) {
      setOpError(err instanceof Error ? err.message : String(err));
    } finally {
      setOpBusy(false);
    }
  };

  const renderEdgeInspector = (edge: TopologyEdge) => {
    const srcPorts = (portsByDevice[edge.sourceDeviceId] ?? [])
      .filter((p) => p.direction === 'Output')
      .sort((a, b) => a.index - b.index);
    const dstPorts = (portsByDevice[edge.targetDeviceId] ?? [])
      .filter((p) => p.direction === 'Input')
      .sort((a, b) => a.index - b.index);
    const srcBpPorts = (blueprintsByDeviceId.get(edge.sourceDeviceId)?.ports ?? []).filter(
      (p) => p.direction === 'Output',
    );
    const dstBpPorts = (blueprintsByDeviceId.get(edge.targetDeviceId)?.ports ?? []).filter(
      (p) => p.direction === 'Input',
    );
    const dstTallies = talliesByDevice[edge.targetDeviceId] ?? [];
    const sigStyle = getSignalTypeStyle(edge.signalType);

    const srcBp = blueprintsByDeviceId.get(edge.sourceDeviceId);
    const dstBp = blueprintsByDeviceId.get(edge.targetDeviceId);
    const srcPortBp =
      edge.sourcePortIndex !== null && edge.sourcePortIndex !== undefined
        ? srcBpPorts.find((p) => p.index === edge.sourcePortIndex) ?? null
        : null;
    const dstPortBp =
      edge.targetPortIndex !== null && edge.targetPortIndex !== undefined
        ? dstBpPorts.find((p) => p.index === edge.targetPortIndex) ?? null
        : null;

    const srcMedia = srcPortBp ? formatPortMediaLabel(srcPortBp.mediaType) : '';
    const dstMedia = dstPortBp ? formatPortMediaLabel(dstPortBp.mediaType) : '';

    const compatibleSignalTypes = getCompatibleSignalTypesForPorts(srcPortBp, dstPortBp);
    const signalTypeOptions =
      edge.signalType && !compatibleSignalTypes.includes(edge.signalType)
        ? [edge.signalType, ...compatibleSignalTypes]
        : compatibleSignalTypes;

    const allowedProtocols = getAllowedProtocolsForEdge(srcBp, srcPortBp, dstBp, dstPortBp);
    const isControlLink =
      edge.signalType === 'Control' ||
      edge.signalType === 'Ethernet' ||
      edge.signalType === 'Tally' ||
      srcPortBp?.mediaType === 'EthernetControl' ||
      srcPortBp?.mediaType === 'Rs232' ||
      srcPortBp?.mediaType === 'Rs422' ||
      srcPortBp?.mediaType === 'TslUmd' ||
      dstPortBp?.mediaType === 'EthernetControl' ||
      dstPortBp?.mediaType === 'Rs232' ||
      dstPortBp?.mediaType === 'Rs422' ||
      dstPortBp?.mediaType === 'TslUmd';

    return (
      <div className="inspector-section">
        <div className="inspector-title-row">
          <h3>Signal Link</h3>
          <span className={`sig-badge ${sigStyle.badgeClass}`}>{sigStyle.label}</span>
        </div>
        <p className="inspector-meta mono muted">
          {nodeLabelsById.get(edge.sourceDeviceId) ?? edge.sourceDeviceId}
          {srcMedia ? ` [${srcMedia}]` : ''} →{' '}
          {nodeLabelsById.get(edge.targetDeviceId) ?? edge.targetDeviceId}
          {dstMedia ? ` [${dstMedia}]` : ''}
        </p>

        {linkValidation && !linkValidation.isCompatible && (
          <div className={`compat-banner compat-banner-${linkValidation.severity.toLowerCase()}`}>
            <strong>{linkValidation.severity}:</strong> {linkValidation.warningMessage}
            {linkValidation.suggestion && <div className="compat-suggestion">{linkValidation.suggestion}</div>}
          </div>
        )}
        {linkValidation && linkValidation.isCompatible && linkValidation.severity === 'Info' && (
          <div className="compat-banner compat-banner-info">
            <strong>Info:</strong> {linkValidation.warningMessage}
            {linkValidation.suggestion && <div className="compat-suggestion">{linkValidation.suggestion}</div>}
          </div>
        )}

        <label className="inspector-field">
          <span>Label</span>
          <input
            type="text"
            value={edge.label ?? ''}
            disabled={!canEdit}
            placeholder="e.g. Tie Line 1"
            onChange={(e) => onUpdateEdge(edge.id, { label: e.target.value || null })}
          />
        </label>

        <label className="inspector-field">
          <span>Wire Tag (Cable Code)</span>
          <input
            type="text"
            value={edge.wireLabel ?? ''}
            disabled={!canEdit}
            placeholder="e.g. 0104-HD, 01-DNT, PPV-1/B-1"
            onChange={(e) => onUpdateEdge(edge.id, { wireLabel: e.target.value || null })}
          />
        </label>

        <label className="inspector-field">
          <span>Bus Group ID (Trunking)</span>
          <input
            type="text"
            value={edge.busGroupId ?? ''}
            disabled={!canEdit}
            placeholder="Auto-grouped if blank"
            onChange={(e) => onUpdateEdge(edge.id, { busGroupId: e.target.value || null })}
          />
        </label>

        <label className="inspector-field">
          <span>Macro Trunk Summary</span>
          <input
            type="text"
            value={edge.aggregatedSummary ?? ''}
            disabled={!canEdit}
            placeholder="e.g. 24x HD-SDI, 8x Audio"
            onChange={(e) => onUpdateEdge(edge.id, { aggregatedSummary: e.target.value || null })}
          />
        </label>

        <label className="inspector-field">
          <span>Signal Type</span>
          <select
            value={edge.signalType ?? 'Generic'}
            disabled={!canEdit}
            onChange={(e) => onUpdateEdge(edge.id, { signalType: e.target.value as SignalType })}
          >
            {signalTypeOptions.map((t) => (
              <option key={t} value={t}>
                {getSignalTypeStyle(t).label}
              </option>
            ))}
          </select>
        </label>

        {isControlLink && allowedProtocols.length > 0 && (
          <label className="inspector-field">
            <span>Control Protocol</span>
            <select
              value={edge.protocolName ?? ''}
              disabled={!canEdit}
              onChange={(e) =>
                onUpdateEdge(edge.id, { protocolName: e.target.value || null })
              }
            >
              <option value="">Auto ({allowedProtocols[0]})</option>
              {allowedProtocols.map((proto) => (
                <option key={proto} value={proto}>
                  {proto}
                </option>
              ))}
            </select>
          </label>
        )}

        <label className="inspector-field">
          <span>Level</span>
          <select
            value={edge.level ?? ''}
            disabled={!canEdit}
            onChange={(e) => onUpdateEdge(edge.id, { level: e.target.value || null })}
          >
            <option value="">Auto / Any</option>
            <option value="Video">Video</option>
            <option value="Audio">Audio</option>
            <option value="Metadata">Metadata</option>
          </select>
        </label>

        <label className="inspector-field">
          <span>Source Output Port</span>
          {srcPorts.length > 0 ? (
            <select
              value={edge.sourcePortIndex ?? ''}
              disabled={!canEdit}
              onChange={(e) =>
                onUpdateEdge(edge.id, {
                  sourcePortIndex: e.target.value === '' ? null : Number(e.target.value),
                })
              }
            >
              <option value="">Unbound (Any Output)</option>
              {srcPorts.map((p) => (
                <option key={p.index} value={p.index}>
                  Out {p.index}: {p.label}
                </option>
              ))}
            </select>
          ) : (
            <input
              type="number"
              min={0}
              disabled={!canEdit}
              value={edge.sourcePortIndex ?? ''}
              placeholder="Optional port index"
              onChange={(e) =>
                onUpdateEdge(edge.id, {
                  sourcePortIndex: e.target.value === '' ? null : Math.max(0, Number(e.target.value)),
                })
              }
            />
          )}
        </label>

        <label className="inspector-field">
          <span>Target Input Port</span>
          {dstPorts.length > 0 ? (
            <select
              value={edge.targetPortIndex ?? ''}
              disabled={!canEdit}
              onChange={(e) =>
                onUpdateEdge(edge.id, {
                  targetPortIndex: e.target.value === '' ? null : Number(e.target.value),
                })
              }
            >
              <option value="">Unbound (Any Input)</option>
              {dstPorts.map((p) => (
                <option key={p.index} value={p.index}>
                  In {p.index}: {p.label}
                </option>
              ))}
            </select>
          ) : dstTallies.length > 0 ? (
            <select
              value={edge.targetPortIndex ?? ''}
              disabled={!canEdit}
              onChange={(e) =>
                onUpdateEdge(edge.id, {
                  targetPortIndex: e.target.value === '' ? null : Number(e.target.value),
                })
              }
            >
              <option value="">Unbound (Any UMD)</option>
              {dstTallies.map((t) => (
                <option key={`${t.screen}-${t.index}`} value={t.index}>
                  UMD {t.index}: {t.text || '(empty)'}
                </option>
              ))}
            </select>
          ) : (
            <input
              type="number"
              min={0}
              disabled={!canEdit}
              value={edge.targetPortIndex ?? ''}
              placeholder="Optional port index"
              onChange={(e) =>
                onUpdateEdge(edge.id, {
                  targetPortIndex: e.target.value === '' ? null : Math.max(0, Number(e.target.value)),
                })
              }
            />
          )}
        </label>

        <div className="inspector-actions">
          <button type="button" className="btn btn-primary btn-sm" onClick={() => onTraceEdge(edge.id)}>
            Trace This Link
          </button>
          {canEdit && (
            <button
              type="button"
              className="btn btn-danger btn-sm"
              onClick={() => onRemoveEdge(edge.id)}
            >
              Remove Link
            </button>
          )}
        </div>
      </div>
    );
  };

  const renderVirtualNodeInspector = (node: TopologyNodePosition) => (
    <div className="inspector-section">
      <div className="inspector-title-row">
        <h3>
          {node.kind === 'Group'
            ? 'Room / Zone'
            : node.kind === 'Subsystem'
              ? 'Macro Subsystem'
              : node.kind === 'OffPageConnector'
                ? 'Off-Page Connector'
                : 'Virtual Node'}
        </h3>
        <span className="badge badge-info">{node.kind}</span>
      </div>
      <p className="inspector-meta mono muted">{node.deviceId}</p>

      <label className="inspector-field">
        <span>Label</span>
        <input
          type="text"
          value={node.label ?? ''}
          disabled={!canEdit}
          onChange={(e) => onUpdateVirtualNode(node.deviceId, { label: e.target.value })}
        />
      </label>

      <label className="inspector-field">
        <span>Subtitle</span>
        <input
          type="text"
          value={node.subtitle ?? ''}
          disabled={!canEdit}
          placeholder="e.g. Studio A / SDI Feed"
          onChange={(e) => onUpdateVirtualNode(node.deviceId, { subtitle: e.target.value || null })}
        />
      </label>

      {node.kind === 'Group' && (
        <div className="inspector-grid-2">
          <label className="inspector-field">
            <span>Width (px)</span>
            <input
              type="number"
              min={220}
              disabled={!canEdit}
              value={node.width ?? 460}
              onChange={(e) =>
                onUpdateVirtualNode(node.deviceId, { width: Math.max(220, Number(e.target.value)) })
              }
            />
          </label>
          <label className="inspector-field">
            <span>Height (px)</span>
            <input
              type="number"
              min={160}
              disabled={!canEdit}
              value={node.height ?? 320}
              onChange={(e) =>
                onUpdateVirtualNode(node.deviceId, { height: Math.max(160, Number(e.target.value)) })
              }
            />
          </label>
        </div>
      )}

      {node.kind === 'Subsystem' && (
        <>
          <label className="inspector-field">
            <span>Child Subdiagram</span>
            <select
              value={node.childTopologyId ?? ''}
              disabled={!canEdit}
              onChange={(e) =>
                onUpdateVirtualNode(node.deviceId, { childTopologyId: e.target.value || null })
              }
            >
              <option value="">None</option>
              {topologies.map((t) => (
                <option key={t.id} value={t.id}>
                  {t.name} ({t.id})
                </option>
              ))}
            </select>
          </label>
          <div className="inspector-actions">
            {node.childTopologyId && onDrillDown && (
              <button
                type="button"
                className="btn btn-primary btn-sm"
                onClick={() => onDrillDown(node.childTopologyId!, node.deviceId)}
              >
                Open Subdiagram
              </button>
            )}
            {canEdit && onCreateSubdiagram && !node.childTopologyId && (
              <button
                type="button"
                className="btn btn-secondary btn-sm"
                onClick={() => onCreateSubdiagram(node.deviceId, node.label || node.deviceId)}
              >
                Create Subdiagram
              </button>
            )}
            {canEdit && onSyncBoundaries && node.childTopologyId && (
              <button
                type="button"
                className="btn btn-secondary btn-sm"
                onClick={onSyncBoundaries}
              >
                Sync Boundary Pins
              </button>
            )}
          </div>
        </>
      )}

      {node.kind === 'OffPageConnector' && (
        <>
          <label className="inspector-field">
            <span>Direction</span>
            <select
              value={node.offPageDirection ?? 'Input'}
              disabled={!canEdit}
              onChange={(e) =>
                onUpdateVirtualNode(node.deviceId, {
                  offPageDirection: e.target.value as RouterPortDirection,
                })
              }
            >
              <option value="Input">Input (From External)</option>
              <option value="Output">Output (To External)</option>
            </select>
          </label>
          <label className="inspector-field">
            <span>External Reference Label</span>
            <input
              type="text"
              value={node.offPageTargetLabel ?? ''}
              disabled={!canEdit}
              placeholder="e.g. A SALA DE CONTROL AUDIO"
              onChange={(e) =>
                onUpdateVirtualNode(node.deviceId, { offPageTargetLabel: e.target.value || null })
              }
            />
          </label>
          <label className="inspector-field">
            <span>Signal Type</span>
            <select
              value={node.signalType ?? 'Generic'}
              disabled={!canEdit}
              onChange={(e) =>
                onUpdateVirtualNode(node.deviceId, { signalType: e.target.value as SignalType })
              }
            >
              {SIGNAL_TYPES.map((t) => (
                <option key={t} value={t}>
                  {getSignalTypeStyle(t).label}
                </option>
              ))}
            </select>
          </label>
          <label className="inspector-field">
            <span>Linked Diagram</span>
            <select
              value={node.linkedTopologyId ?? ''}
              disabled={!canEdit}
              onChange={(e) =>
                onUpdateVirtualNode(node.deviceId, { linkedTopologyId: e.target.value || null })
              }
            >
              <option value="">Parent (default)</option>
              {topologies.map((t) => (
                <option key={t.id} value={t.id}>
                  {t.name}
                </option>
              ))}
            </select>
          </label>
          <label className="inspector-field">
            <span>Linked Boundary Pin ID</span>
            <input
              type="text"
              value={node.linkedBoundaryPortId ?? ''}
              disabled={!canEdit}
              placeholder="Matches parent pin id"
              onChange={(e) =>
                onUpdateVirtualNode(node.deviceId, { linkedBoundaryPortId: e.target.value || null })
              }
            />
          </label>
        </>
      )}

      <label className="inspector-field">
        <span>Kind</span>
        <select
          value={node.kind ?? 'VirtualSource'}
          disabled={!canEdit}
          onChange={(e) =>
            onUpdateVirtualNode(node.deviceId, { kind: e.target.value as TopologyNodeKind })
          }
        >
          <option value="VirtualSource">Virtual Source</option>
          <option value="VirtualDestination">Virtual Destination</option>
          <option value="Group">Room / Group</option>
          <option value="Subsystem">Macro Subsystem</option>
          <option value="OffPageConnector">Off-Page Connector</option>
        </select>
      </label>

      <div className="inspector-actions">
        {node.kind !== 'Group' && (
          <button
            type="button"
            className="btn btn-primary btn-sm"
            onClick={() =>
              onTraceNode(
                node.deviceId,
                null,
                node.kind === 'VirtualSource' ||
                  (node.kind === 'OffPageConnector' && (node.offPageDirection ?? 'Input') === 'Input'),
                'Video',
              )
            }
          >
            Trace Signal
          </button>
        )}
        {canEdit && (
          <button
            type="button"
            className="btn btn-danger btn-sm"
            onClick={() => onRemoveVirtualNode(node.deviceId)}
          >
            Delete Node
          </button>
        )}
      </div>
    </div>
  );

  const renderDeviceInspector = (node: TopologyNodePosition, device: DeviceSummary) => {
    const devAlarms = (alarmsByDevice.get(device.id) ?? []).filter((a) => a.state === 'Active');
    const bp = blueprintsByDeviceId.get(device.id) ?? null;
    const vhConfig = routerConfigsByDevice?.[device.id] ?? null;
    const hasConfigControl = device.capabilities.includes('RouterConfigurationControl');
    const canRoute = device.capabilities.includes('RouterControl') && canOperate && Boolean(onQuickRoute);
    const canLock = device.capabilities.includes('RouterLockControl') && canOperate && Boolean(onQuickToggleLock);
    const canControlSignal =
      device.capabilities.includes('SignalSourceProvider') && canOperate && Boolean(onSetSignalState);

    const bncCount = vhConfig
      ? Object.values(vhConfig.videoInputStatuses).filter((s) => s === 'Bnc').length +
        Object.values(vhConfig.videoOutputStatuses).filter((s) => s === 'Bnc').length
      : 0;
    const optCount = vhConfig
      ? Object.values(vhConfig.videoInputStatuses).filter((s) => s === 'Optical').length +
        Object.values(vhConfig.videoOutputStatuses).filter((s) => s === 'Optical').length
      : 0;
    const noneCount = vhConfig
      ? Object.values(vhConfig.videoInputStatuses).filter((s) => s === 'None').length +
        Object.values(vhConfig.videoOutputStatuses).filter((s) => s === 'None').length
      : 0;
    const ownedLocksCount = vhConfig
      ? Object.values(vhConfig.videoOutputLocks).filter((l) => l === 'Owned').length +
        Object.values(vhConfig.monitoringOutputLocks).filter((l) => l === 'Owned').length +
        Object.values(vhConfig.serialPortLocks).filter((l) => l === 'Owned').length
      : 0;
    const otherLocksCount = vhConfig
      ? Object.values(vhConfig.videoOutputLocks).filter((l) => l === 'LockedByOther').length +
        Object.values(vhConfig.monitoringOutputLocks).filter((l) => l === 'LockedByOther').length +
        Object.values(vhConfig.serialPortLocks).filter((l) => l === 'LockedByOther').length
      : 0;
    const serialSummary = vhConfig
      ? Object.entries(vhConfig.serialPortDirections)
          .sort((a, b) => Number(a[0]) - Number(b[0]))
          .map(([idx, dir]) => `S${Number(idx) + 1}:${dir === 'Control' ? 'CTRL' : dir === 'Slave' ? 'SLV' : 'AUTO'}`)
          .join(' ')
      : '';

    const handleSignalPreset = async (presence: SignalPresence, syncLocked = true) => {
      if (!onSetSignalState) return;
      setOpBusy(true);
      setOpError(null);
      setOpMessage(null);
      try {
        await onSetSignalState(device.id, { portIndex: 0, presence, syncLocked });
        setOpMessage(`Port 0 → ${presence} (sync=${syncLocked ? 'locked' : 'lost'})`);
      } catch (err) {
        setOpError(err instanceof Error ? err.message : String(err));
      } finally {
        setOpBusy(false);
      }
    };

    return (
      <div className="inspector-section">
        <div className="inspector-title-row">
          <h3>{device.name}</h3>
          <span className="badge badge-info">{device.protocol}</span>
        </div>
        <p className="inspector-meta mono muted">
          {device.id} · {device.endpoint}
        </p>
        <div className="inspector-kv">
          <span>State</span>
          <strong>{device.connectionState}</strong>
        </div>
        <div className="inspector-kv">
          <span>Active Alarms</span>
          <strong>{devAlarms.length}</strong>
        </div>

        {onUpdateDeviceNodeMeta && (
          <div className="inspector-subsection">
            <h4>Broadcast CAD Block</h4>
            <div className="inspector-grid-2">
              <label className="inspector-field">
                <span>Rack</span>
                <input
                  type="text"
                  value={node.rackLocation ?? ''}
                  disabled={!canEdit}
                  placeholder="R-B1"
                  onChange={(e) =>
                    onUpdateDeviceNodeMeta(node.deviceId, { rackLocation: e.target.value || null })
                  }
                />
              </label>
              <label className="inspector-field">
                <span>Patch / U</span>
                <input
                  type="text"
                  value={node.patchPanelRef ?? ''}
                  disabled={!canEdit}
                  placeholder="P41"
                  onChange={(e) =>
                    onUpdateDeviceNodeMeta(node.deviceId, { patchPanelRef: e.target.value || null })
                  }
                />
              </label>
            </div>
            <div className="inspector-grid-2">
              <label className="inspector-field">
                <span>Brand</span>
                <input
                  type="text"
                  value={node.brand ?? ''}
                  disabled={!canEdit}
                  placeholder="BLACKMAGIC"
                  onChange={(e) =>
                    onUpdateDeviceNodeMeta(node.deviceId, { brand: e.target.value || null })
                  }
                />
              </label>
              <label className="inspector-field">
                <span>Model</span>
                <input
                  type="text"
                  value={node.model ?? ''}
                  disabled={!canEdit}
                  placeholder="SMARTHUB 20x20"
                  onChange={(e) =>
                    onUpdateDeviceNodeMeta(node.deviceId, { model: e.target.value || null })
                  }
                />
              </label>
            </div>
            {roomOptions.length > 0 && (
              <label className="inspector-field">
                <span>Room / Zone</span>
                <select
                  value={node.groupId ?? ''}
                  disabled={!canEdit}
                  onChange={(e) =>
                    onUpdateDeviceNodeMeta(node.deviceId, { groupId: e.target.value || null })
                  }
                >
                  <option value="">Unassigned</option>
                  {roomOptions.map((r) => (
                    <option key={r.id} value={r.id}>
                      {r.label}
                    </option>
                  ))}
                </select>
              </label>
            )}
            <label className="inspector-field">
              <span>Subdiagram (Optional)</span>
              <select
                value={node.childTopologyId ?? ''}
                disabled={!canEdit}
                onChange={(e) =>
                  onUpdateDeviceNodeMeta(node.deviceId, { childTopologyId: e.target.value || null })
                }
              >
                <option value="">None</option>
                {topologies.map((t) => (
                  <option key={t.id} value={t.id}>
                    {t.name} ({t.id})
                  </option>
                ))}
              </select>
            </label>
            <div className="inspector-actions">
              {node.childTopologyId && onDrillDown && (
                <button
                  type="button"
                  className="btn btn-primary btn-sm"
                  onClick={() => onDrillDown(node.childTopologyId!, node.deviceId)}
                >
                  Open Subdiagram
                </button>
              )}
              {canEdit && onCreateSubdiagram && !node.childTopologyId && (
                <button
                  type="button"
                  className="btn btn-secondary btn-sm"
                  onClick={() => onCreateSubdiagram(node.deviceId, device.name)}
                >
                  + Subdiagram
                </button>
              )}
            </div>
          </div>
        )}

        {hasConfigControl && vhConfig && (
          <div className="blueprint-card blueprint-card-compact">
            <div className="blueprint-card-header">
              <strong>{vhConfig.modelName ?? device.name}</strong>
              <span className={`badge ${vhConfig.takeMode ? 'badge-warning' : 'badge-connected'}`}>
                Take: {vhConfig.takeMode ? 'ON' : 'OFF'}
              </span>
            </div>
            <div className="inspector-kv">
              <span>Protocol</span>
              <span className="mono">v{vhConfig.protocolVersion ?? '2.8'}</span>
            </div>
            {(bncCount > 0 || optCount > 0 || noneCount > 0) && (
              <div className="inspector-kv">
                <span>Video SDI HW</span>
                <span className="mono">BNC:{bncCount} OPT:{optCount} NONE:{noneCount}</span>
              </div>
            )}
            {(ownedLocksCount > 0 || otherLocksCount > 0) && (
              <div className="inspector-kv">
                <span>Locks</span>
                <span className="mono">O:{ownedLocksCount} L:{otherLocksCount}</span>
              </div>
            )}
            {serialSummary && (
              <div className="inspector-kv">
                <span>RS-422 (DB9)</span>
                <span className="mono">{serialSummary}</span>
              </div>
            )}
          </div>
        )}

        {bp && (
          <div className="blueprint-card blueprint-card-compact">
            <div className="blueprint-card-header">
              <strong>{bp.controlProtocol}</strong>
              <span className="badge badge-info">{bp.role}</span>
            </div>
            <p className="blueprint-card-desc">{bp.description}</p>
            {bp.configurationGuide && (
              <p className="blueprint-card-guide">
                <strong>Config:</strong> {bp.configurationGuide}
              </p>
            )}
            {bp.operations && bp.operations.length > 0 && (
              <ul className="blueprint-ops-list">
                {bp.operations.map((op) => (
                  <li key={op.name}>
                    <strong>{op.name}:</strong> {op.description}
                  </li>
                ))}
              </ul>
            )}
          </div>
        )}

        <div className="inspector-actions">
          <button
            type="button"
            className="btn btn-primary btn-sm"
            onClick={() => onTraceNode(node.deviceId, null, true, 'Video')}
          >
            Trace Flow
          </button>
          <button
            type="button"
            className="btn btn-secondary btn-sm"
            onClick={() => onInspectDevice(device.id)}
          >
            Open Operations
          </button>
          {hasConfigControl && onOpenVideohubSetup && (
            <button
              type="button"
              className="btn btn-secondary btn-sm"
              onClick={() => onOpenVideohubSetup(device.id)}
            >
              Open Internal Setup
            </button>
          )}
          {onOpenSimulatorBench && device.endpoint.startsWith('127.0.10.') && (
            <button
              type="button"
              className="btn btn-secondary btn-sm"
              onClick={() => onOpenSimulatorBench(device.id)}
            >
              Open in Simulator Bench
            </button>
          )}
          {canEdit && onDeleteDevice && (
            <button
              type="button"
              className="btn btn-sm badge-critical"
              onClick={() => void onDeleteDevice(device.id)}
            >
              Delete Device
            </button>
          )}
        </div>

        {canRoute && (
          <div className="inspector-subsection">
            <h4>Quick Route</h4>

            {activeLevels.length > 1 && (
              <label className="inspector-field">
                <span>Level</span>
                <select value={routeLevel} onChange={(e) => setRouteLevel(e.target.value)}>
                  {activeLevels.map((lvl) => (
                    <option key={lvl} value={lvl}>
                      {lvl}
                    </option>
                  ))}
                </select>
              </label>
            )}

            <label className="inspector-field">
              <span>Destination (Output)</span>
              {routerOutputs.length > 0 ? (
                <select value={routeDest} onChange={(e) => setRouteDest(Number(e.target.value))}>
                  {routerOutputs.map((p) => (
                    <option key={p.index} value={p.index}>
                      Out {p.index}: {p.label} {p.isLocked ? '🔒' : ''}
                    </option>
                  ))}
                </select>
              ) : (
                <input
                  type="number"
                  min={0}
                  value={routeDest}
                  onChange={(e) => setRouteDest(Math.max(0, Number(e.target.value)))}
                />
              )}
            </label>

            <label className="inspector-field">
              <span>Source (Input)</span>
              {routerInputs.length > 0 ? (
                <select value={routeSrc} onChange={(e) => setRouteSrc(Number(e.target.value))}>
                  {routerInputs.map((p) => (
                    <option key={p.index} value={p.index}>
                      In {p.index}: {p.label}
                    </option>
                  ))}
                </select>
              ) : (
                <input
                  type="number"
                  min={0}
                  value={routeSrc}
                  onChange={(e) => setRouteSrc(Math.max(0, Number(e.target.value)))}
                />
              )}
            </label>

            <div className="inspector-actions">
              <button
                type="button"
                className="btn btn-primary btn-sm"
                disabled={opBusy || selectedOutputCrosspoint?.isLocked}
                onClick={() => void handleQuickTake()}
              >
                {opBusy ? 'Working…' : 'Take'}
              </button>

              {canLock && selectedOutputCrosspoint && (
                <button
                  type="button"
                  className="btn btn-secondary btn-sm"
                  disabled={opBusy}
                  onClick={() => void handleToggleLock()}
                >
                  {selectedOutputCrosspoint.isLocked ? 'Unlock Out' : 'Lock Out'}
                </button>
              )}
            </div>

            {opMessage && <p className="inspector-ok">{opMessage}</p>}
            {opError && <p className="inline-error">{opError}</p>}
          </div>
        )}

        {canControlSignal && (
          <div className="inspector-subsection">
            <h4>Simulated Signal Control</h4>
            <div className="inspector-actions">
              <button type="button" className="btn btn-secondary btn-sm" disabled={opBusy} onClick={() => void handleSignalPreset('Present', true)}>
                Live
              </button>
              <button type="button" className="btn btn-secondary btn-sm" disabled={opBusy} onClick={() => void handleSignalPreset('Bars', true)}>
                Bars
              </button>
              <button type="button" className="btn btn-secondary btn-sm" disabled={opBusy} onClick={() => void handleSignalPreset('Black', true)}>
                Black
              </button>
              <button type="button" className="btn btn-danger btn-sm" disabled={opBusy} onClick={() => void handleSignalPreset('LossOfSignal', false)}>
                LOS
              </button>
            </div>
            {opMessage && <p className="inspector-ok">{opMessage}</p>}
            {opError && <p className="inline-error">{opError}</p>}
          </div>
        )}
      </div>
    );
  };

  return (
    <aside className="topology-inspector" aria-label="Topology inspector">
      {selectedEdge ? (
        renderEdgeInspector(selectedEdge)
      ) : selectedNode ? (
        (selectedNode.kind ?? 'Device') === 'Device' && selectedDevice ? (
          renderDeviceInspector(selectedNode, selectedDevice)
        ) : (
          renderVirtualNodeInspector(selectedNode)
        )
      ) : (
        <div className="inspector-section">
          <h3>Inspector</h3>
          <p className="muted" style={{ fontSize: '0.8rem', marginTop: '0.35rem' }}>
            Select a device, virtual node, or signal link to inspect properties, bind router ports,
            trace paths, or perform quick routing.
          </p>
        </div>
      )}

      {probeResult && (
        <div className="inspector-section probe-card">
          <div className="inspector-title-row">
            <h4>Signal Probe</h4>
            {probeResult.essence ? (
              <span className={`presence-pill ${PRESENCE_BADGES[probeResult.essence.presence].cls}`}>
                {PRESENCE_BADGES[probeResult.essence.presence].label}
              </span>
            ) : (
              <span className="presence-pill presence-pill-black">NO FEED</span>
            )}
          </div>
          {probeResult.essence ? (
            <>
              <div className="inspector-kv">
                <span>Signal</span>
                <strong>{probeResult.essence.signalName}</strong>
              </div>
              <div className="inspector-kv">
                <span>Origin</span>
                <span className="mono">{probeResult.essence.sourceDeviceId} (Out {probeResult.essence.sourcePortIndex})</span>
              </div>
              <div className="inspector-kv">
                <span>Format</span>
                <span className="mono">{probeResult.essence.videoFormat} · {probeResult.essence.mediaLabel}</span>
              </div>
              <div className="inspector-kv">
                <span>Audio</span>
                <span className="mono">
                  {probeResult.essence.audioChannels}ch
                  {probeResult.essence.audioLevelDbfs !== null && probeResult.essence.audioLevelDbfs !== undefined
                    ? ` · ${probeResult.essence.audioLevelDbfs.toFixed(1)} dBFS`
                    : ' · N/A'}
                </span>
              </div>
              <div className="inspector-kv">
                <span>Sync</span>
                <strong>{probeResult.essence.syncLocked ? 'Locked' : 'Unlocked'}</strong>
              </div>
            </>
          ) : (
            <p className="muted" style={{ fontSize: '0.75rem', margin: 0 }}>
              No active signal source resolved upstream of this point.
            </p>
          )}
          {probeResult.isImpacted && probeResult.impactReason && (
            <div className="compat-banner compat-banner-error">
              {probeResult.impactReason}
            </div>
          )}
        </div>
      )}

      {activeTrace && activeTrace.hops.length > 0 && (
        <div className="inspector-section inspector-trace">
          <div className="inspector-title-row">
            <h4>Active Trace ({activeTrace.hops.length} hops)</h4>
            <button type="button" className="btn btn-secondary btn-sm" onClick={onClearTrace}>
              Clear
            </button>
          </div>
          <ol className="trace-breadcrumb">
            {activeTrace.hops.map((hop, idx) => (
              <li
                key={`${hop.nodeId}-${hop.edgeId ?? 'origin'}-${idx}`}
                className={`trace-hop trace-hop-${hop.direction}`}
              >
                <span className="trace-hop-node">
                  {nodeLabelsById.get(hop.nodeId) ?? hop.nodeId}
                </span>
                {hop.portLabel && <span className="trace-hop-port mono">{hop.portLabel}</span>}
                {hop.signalType && (
                  <span className={`sig-badge ${getSignalTypeStyle(hop.signalType).badgeClass}`}>
                    {getSignalTypeStyle(hop.signalType).label}
                  </span>
                )}
              </li>
            ))}
          </ol>
        </div>
      )}
    </aside>
  );
}
