import { useEffect, useMemo, useState } from 'react';
import { apiClient } from '../../services/apiClient';
import type {
  AuthStatus,
  DeviceSummary,
  RouterPort,
  TieLineExecutionResult,
  TieLineRoutePlan,
  TopologySummary,
} from '../../types/broadcast';

interface TieLineRouterPanelProps {
  devices: DeviceSummary[];
  portsByDevice: Record<string, RouterPort[]>;
  authStatus: AuthStatus | null;
  onExecuted?: () => Promise<void>;
}

export function TieLineRouterPanel({
  devices,
  portsByDevice,
  authStatus,
  onExecuted,
}: TieLineRouterPanelProps) {
  const routers = useMemo(
    () => devices.filter((d) => d.capabilities.includes('RouterControl')),
    [devices],
  );
  const canExecute =
    !authStatus?.authEnabled || authStatus.role === 'Operator' || authStatus.role === 'Admin';

  const [topologies, setTopologies] = useState<TopologySummary[]>([]);
  const [topologyId, setTopologyId] = useState('default');
  const [sourceDeviceId, setSourceDeviceId] = useState(routers[0]?.id ?? '');
  const [sourcePortIndex, setSourcePortIndex] = useState(0);
  const [targetDeviceId, setTargetDeviceId] = useState(routers[1]?.id ?? routers[0]?.id ?? '');
  const [targetPortIndex, setTargetPortIndex] = useState(0);
  const [level, setLevel] = useState('Video');
  const [plan, setPlan] = useState<TieLineRoutePlan | null>(null);
  const [execResult, setExecResult] = useState<TieLineExecutionResult | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    void apiClient
      .getTopologies()
      .then((list) => setTopologies(list))
      .catch(() => {});
  }, []);

  useEffect(() => {
    if (routers.length > 0 && !routers.some((r) => r.id === sourceDeviceId)) {
      setSourceDeviceId(routers[0].id);
    }
    if (routers.length > 0 && !routers.some((r) => r.id === targetDeviceId)) {
      setTargetDeviceId(routers[1]?.id ?? routers[0].id);
    }
  }, [routers, sourceDeviceId, targetDeviceId]);

  const sourceInputs = useMemo(
    () =>
      (portsByDevice[sourceDeviceId] ?? [])
        .filter((p) => p.direction === 'Input')
        .sort((a, b) => a.index - b.index),
    [portsByDevice, sourceDeviceId],
  );

  const targetOutputs = useMemo(
    () =>
      (portsByDevice[targetDeviceId] ?? [])
        .filter((p) => p.direction === 'Output')
        .sort((a, b) => a.index - b.index),
    [portsByDevice, targetDeviceId],
  );

  const handlePlan = async () => {
    setBusy(true);
    setError(null);
    setExecResult(null);
    try {
      const res = await apiClient.planTieLineRoute({
        topologyId,
        sourceDeviceId,
        sourcePortIndex,
        targetDeviceId,
        targetPortIndex,
        level,
      });
      setPlan(res);
      if (!res.succeeded && res.error) setError(res.error);
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusy(false);
    }
  };

  const handleExecute = async () => {
    if (!canExecute) return;
    setBusy(true);
    setError(null);
    try {
      const res = await apiClient.executeTieLineRoute({
        topologyId,
        sourceDeviceId,
        sourcePortIndex,
        targetDeviceId,
        targetPortIndex,
        level,
      });
      setExecResult(res);
      if (onExecuted) await onExecuted();
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusy(false);
    }
  };

  if (routers.length === 0) return null;

  return (
    <section className="panel tieline-panel">
      <div className="panel-header">
        <div>
          <h2>Multi-Router Tie-Line Routing</h2>
          <p className="panel-subtitle">
            Automatic BFS path resolution over free tie-lines with best-effort rollback
          </p>
        </div>
      </div>

      <div className="auto-form-grid">
        <label className="inspector-field">
          <span>Topology View</span>
          <select value={topologyId} onChange={(e) => setTopologyId(e.target.value)}>
            {topologies.length === 0 ? (
              <option value="default">Default</option>
            ) : (
              topologies.map((t) => (
                <option key={t.id} value={t.id}>
                  {t.name}
                </option>
              ))
            )}
          </select>
        </label>
        <label className="inspector-field">
          <span>Source Router</span>
          <select value={sourceDeviceId} onChange={(e) => setSourceDeviceId(e.target.value)}>
            {routers.map((r) => (
              <option key={r.id} value={r.id}>
                {r.name}
              </option>
            ))}
          </select>
        </label>
        <label className="inspector-field">
          <span>Source Input</span>
          {sourceInputs.length > 0 ? (
            <select value={sourcePortIndex} onChange={(e) => setSourcePortIndex(Number(e.target.value))}>
              {sourceInputs.map((p) => (
                <option key={p.index} value={p.index}>
                  In {p.index + 1}: {p.label}
                </option>
              ))}
            </select>
          ) : (
            <input
              type="number"
              min={0}
              value={sourcePortIndex}
              onChange={(e) => setSourcePortIndex(Math.max(0, Number(e.target.value) || 0))}
            />
          )}
        </label>
        <label className="inspector-field">
          <span>Destination Router</span>
          <select value={targetDeviceId} onChange={(e) => setTargetDeviceId(e.target.value)}>
            {routers.map((r) => (
              <option key={r.id} value={r.id}>
                {r.name}
              </option>
            ))}
          </select>
        </label>
        <label className="inspector-field">
          <span>Destination Output</span>
          {targetOutputs.length > 0 ? (
            <select value={targetPortIndex} onChange={(e) => setTargetPortIndex(Number(e.target.value))}>
              {targetOutputs.map((p) => (
                <option key={p.index} value={p.index}>
                  Out {p.index + 1}: {p.label} {p.isLocked ? '🔒' : ''}
                </option>
              ))}
            </select>
          ) : (
            <input
              type="number"
              min={0}
              value={targetPortIndex}
              onChange={(e) => setTargetPortIndex(Math.max(0, Number(e.target.value) || 0))}
            />
          )}
        </label>
        <label className="inspector-field">
          <span>Level</span>
          <select value={level} onChange={(e) => setLevel(e.target.value)}>
            <option value="Video">Video</option>
            <option value="Monitoring">Monitoring</option>
            <option value="Serial">Serial</option>
          </select>
        </label>
      </div>

      <div className="vh-badge-row">
        <button type="button" className="btn btn-secondary btn-sm" disabled={busy} onClick={() => void handlePlan()}>
          Plan Route
        </button>
        <button
          type="button"
          className="btn btn-primary btn-sm"
          disabled={busy || !canExecute}
          onClick={() => void handleExecute()}
        >
          {busy ? 'Routing…' : 'Execute Multi-Hop Take'}
        </button>
      </div>

      {error && <p className="inline-error">{error}</p>}

      {plan && plan.succeeded && (
        <div className="tieline-chain">
          {plan.hops.map((hop, idx) => (
            <span key={`${hop.deviceId}-${idx}`} className="tieline-hop mono">
              {hop.deviceId}: In {hop.sourcePortIndex + 1} → Out {hop.destinationPortIndex + 1}
              {idx < plan.hops.length - 1 ? ' ⇒ ' : ''}
            </span>
          ))}
        </div>
      )}

      {execResult && (
        <div className={`auto-test-banner ${execResult.allSucceeded ? 'auto-ok' : 'auto-fail'}`}>
          <strong>
            {execResult.allSucceeded
              ? `Multi-hop complete (${execResult.hopResults.length} hops)`
              : `Failed${execResult.rolledBack ? ' (rolled back previous hops)' : ''}`}
          </strong>
          {execResult.error ? ` — ${execResult.error}` : ''}
        </div>
      )}
    </section>
  );
}
