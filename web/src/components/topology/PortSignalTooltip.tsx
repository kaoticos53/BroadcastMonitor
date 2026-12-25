import { useMemo } from 'react';
import type {
  PortHardwareStatus,
  PortMediaType,
  PortTechnicalMetric,
  PortTechnicalSnapshot,
  SignalPresence,
} from '../../types/broadcast';
import { formatPortMediaLabel } from '../../utils/portMedia';

interface PortSignalTooltipProps {
  open: boolean;
  loading: boolean;
  error: string | null;
  anchor: { x: number; y: number };
  snapshot: PortTechnicalSnapshot | null;
  onMouseEnter?: () => void;
  onMouseLeave?: () => void;
  onPinInInspector?: (snapshot: PortTechnicalSnapshot) => void;
}

const PRESENCE_META: Record<SignalPresence, { label: string; cls: string }> = {
  Present: { label: 'LIVE', cls: 'presence-present' },
  Bars: { label: 'BARS', cls: 'presence-bars' },
  Black: { label: 'BLACK', cls: 'presence-black' },
  LossOfSignal: { label: 'LOS', cls: 'presence-los' },
  Degraded: { label: 'DEGRADED', cls: 'presence-degraded' },
};

function resolveConnectorBadge(
  status?: PortHardwareStatus | null,
  mediaType?: PortMediaType | null,
): { text: string; cls: string } | null {
  if (mediaType === 'Rs422' || mediaType === 'Rs232') {
    return { text: 'DB9', cls: 'port-hw-db9' };
  }
  if (status === 'Bnc') return { text: 'BNC', cls: 'port-hw-bnc' };
  if (status === 'Optical') return { text: 'OPT', cls: 'port-hw-opt' };
  if (status === 'None') return { text: 'NONE', cls: 'port-hw-none' };
  return null;
}

export function PortSignalTooltip({
  open,
  loading,
  error,
  anchor,
  snapshot,
  onMouseEnter,
  onMouseLeave,
  onPinInInspector,
}: PortSignalTooltipProps) {
  const groupedMetrics = useMemo(() => {
    const map = new Map<string, PortTechnicalMetric[]>();
    for (const metric of snapshot?.metrics ?? []) {
      const cat = metric.category || 'General';
      const list = map.get(cat) ?? [];
      list.push(metric);
      map.set(cat, list);
    }
    return Array.from(map.entries());
  }, [snapshot?.metrics]);

  if (!open) return null;

  const vw = typeof window !== 'undefined' ? window.innerWidth : 1280;
  const vh = typeof window !== 'undefined' ? window.innerHeight : 720;
  const left = Math.max(8, Math.min(anchor.x + 14, vw - 336));
  const top = Math.max(8, Math.min(anchor.y + 14, vh - 320));

  const connector = resolveConnectorBadge(snapshot?.hardwareStatus, snapshot?.mediaType);
  const presence = snapshot?.essence ? PRESENCE_META[snapshot.essence.presence] : null;
  const effectiveTitle =
    snapshot?.label?.effectiveLabel ??
    (snapshot ? `${snapshot.direction.toUpperCase()} ${snapshot.portIndex + 1}` : 'Port Signal');
  const showFixedSub =
    snapshot?.label?.fixedLabel && snapshot.label.fixedLabel !== effectiveTitle;

  const hopsChain =
    snapshot && snapshot.pathHops.length > 0
      ? snapshot.pathHops
          .map((h) => {
            const p = h.outputPortIndex ?? h.inputPortIndex;
            return p !== null && p !== undefined ? `${h.deviceId}:${p + 1}` : h.deviceId;
          })
          .join(' → ')
      : null;

  return (
    <div
      role="tooltip"
      aria-live="polite"
      className="port-tooltip-card"
      style={{ left, top }}
      onMouseEnter={onMouseEnter}
      onMouseLeave={onMouseLeave}
    >
      {loading ? (
        <div className="port-tooltip-muted">Inspecting signal telemetry…</div>
      ) : error ? (
        <div className="port-tooltip-error">{error}</div>
      ) : snapshot ? (
        <>
          <div className="port-tooltip-header">
            <div className="port-tooltip-title-wrap">
              <strong className="port-tooltip-title">{effectiveTitle}</strong>
              {showFixedSub && (
                <span className="port-tooltip-sub muted">Fixed: {snapshot.label?.fixedLabel}</span>
              )}
              <span className="port-tooltip-sub mono muted">
                {snapshot.nodeId} · {snapshot.direction.toUpperCase()} {snapshot.portIndex + 1} · {snapshot.level}
              </span>
            </div>
            <div className="port-tooltip-badges">
              {connector && (
                <span className={`port-hw-pill ${connector.cls}`}>{connector.text}</span>
              )}
              {snapshot.mediaType && (
                <span className="port-media-tag">{formatPortMediaLabel(snapshot.mediaType)}</span>
              )}
              {presence && (
                <span className={`presence-pill ${presence.cls}`}>{presence.label}</span>
              )}
            </div>
          </div>

          {snapshot.label?.tracedSourceLabel &&
            snapshot.label.tracedSourceLabel !== effectiveTitle && (
              <div className="port-tooltip-kv">
                <span>Source</span>
                <span className="mono">{snapshot.label.tracedSourceLabel}</span>
              </div>
            )}

          {hopsChain && (
            <div className="port-tooltip-path mono" title={hopsChain}>
              {hopsChain}
            </div>
          )}

          {snapshot.isImpacted && snapshot.impactReason && (
            <div className="port-tooltip-warning">{snapshot.impactReason}</div>
          )}

          {snapshot.essence && (
            <div className="port-tooltip-section">
              <div className="port-tooltip-kv">
                <span>Format</span>
                <span className="mono">
                  {snapshot.essence.videoFormat} · {snapshot.essence.mediaLabel}
                </span>
              </div>
              <div className="port-tooltip-kv">
                <span>Audio</span>
                <span className="mono">
                  {snapshot.essence.audioChannels}ch
                  {snapshot.essence.audioLevelDbfs !== null &&
                  snapshot.essence.audioLevelDbfs !== undefined
                    ? ` · ${snapshot.essence.audioLevelDbfs.toFixed(1)} dBFS`
                    : ''}
                </span>
              </div>
              <div className="port-tooltip-kv">
                <span>Sync / Tally</span>
                <span className="mono">
                  {snapshot.essence.syncLocked ? 'Locked' : 'Unlocked'} · {snapshot.essence.tallyState}
                </span>
              </div>
            </div>
          )}

          {groupedMetrics.length > 0 && (
            <div className="port-tooltip-section">
              {groupedMetrics.map(([category, metrics]) => (
                <div key={category} className="port-tooltip-metric-group">
                  <div className="port-tooltip-cat">{category}</div>
                  {metrics.map((m) => (
                    <div key={`${m.sourceDeviceId}:${m.id}`} className="port-tooltip-kv">
                      <span className="port-tooltip-metric-name">
                        {m.name}
                        {m.isInheritedFromUpstream && (
                          <span className="port-tooltip-via mono">via {m.sourceDeviceId}</span>
                        )}
                      </span>
                      <span className="mono port-tooltip-metric-val">
                        {m.valueText}
                        {m.unit ? ` ${m.unit}` : ''}
                      </span>
                    </div>
                  ))}
                </div>
              ))}
            </div>
          )}

          {snapshot.activeAlarms.length > 0 && (
            <div className="port-tooltip-section">
              <div className="port-tooltip-cat">Active Alarms</div>
              {snapshot.activeAlarms.slice(0, 3).map((alarm) => (
                <div key={alarm.id} className="port-tooltip-alarm">
                  <span
                    className={`badge ${
                      alarm.severity === 'Critical' ? 'badge-critical' : 'badge-warning'
                    }`}
                  >
                    {alarm.severity}
                  </span>
                  <span>{alarm.message}</span>
                </div>
              ))}
            </div>
          )}

          {onPinInInspector && (
            <div className="port-tooltip-actions">
              <button
                type="button"
                className="btn btn-secondary btn-sm"
                onClick={() => onPinInInspector(snapshot)}
              >
                Pin in Inspector
              </button>
            </div>
          )}
        </>
      ) : null}
    </div>
  );
}
