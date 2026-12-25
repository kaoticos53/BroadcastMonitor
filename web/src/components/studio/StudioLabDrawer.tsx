import { useEffect, useMemo, useState } from 'react';
import { apiClient } from '../../services/apiClient';
import type {
  AuthStatus,
  DeviceSummary,
  LabApplyResult,
  LabFaultResult,
  StudioLabScenario,
} from '../../types/broadcast';

interface StudioLabDrawerProps {
  open: boolean;
  devices: DeviceSummary[];
  authStatus: AuthStatus | null;
  onClose: () => void;
  onScenarioApplied: (result: LabApplyResult) => Promise<void>;
}

export function StudioLabDrawer({
  open,
  devices,
  authStatus,
  onClose,
  onScenarioApplied,
}: StudioLabDrawerProps) {
  const [scenarios, setScenarios] = useState<StudioLabScenario[]>([]);
  const [loading, setLoading] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [applyFeedback, setApplyFeedback] = useState<LabApplyResult | null>(null);
  const [faultFeedback, setFaultFeedback] = useState<LabFaultResult | null>(null);
  const [externalDeviceId, setExternalDeviceId] = useState('vh-40x40');

  const canAdmin = !authStatus?.authEnabled || authStatus.role === 'Admin';
  const canOperate =
    !authStatus?.authEnabled || authStatus.role === 'Operator' || authStatus.role === 'Admin';

  const signalSources = useMemo(
    () => devices.filter((d) => d.capabilities.includes('SignalSourceProvider')),
    [devices],
  );

  const externalDevices = useMemo(
    () => devices.filter((d) => !d.capabilities.includes('SignalSourceProvider') && d.protocol !== 'Simulated'),
    [devices],
  );

  useEffect(() => {
    if (!open) return;
    setLoading(true);
    setError(null);
    void apiClient
      .getLabScenarios()
      .then((list) => setScenarios(list))
      .catch((err: unknown) => setError(err instanceof Error ? err.message : String(err)))
      .finally(() => setLoading(false));
  }, [open]);

  useEffect(() => {
    if (externalDevices.length > 0 && !externalDevices.some((d) => d.id === externalDeviceId)) {
      setExternalDeviceId(externalDevices[0].id);
    }
  }, [externalDevices, externalDeviceId]);

  if (!open) return null;

  const handleApply = async (scenarioId: string) => {
    setBusy(true);
    setError(null);
    setApplyFeedback(null);
    try {
      const res = await apiClient.applyLabScenario(scenarioId);
      setApplyFeedback(res);
      await onScenarioApplied(res);
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusy(false);
    }
  };

  const handleFault = async (deviceId: string, faultType: string, latencyMs?: number) => {
    setBusy(true);
    setError(null);
    setFaultFeedback(null);
    try {
      const res = await apiClient.injectLabFault({ deviceId, faultType, latencyMs });
      setFaultFeedback(res);
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="modal-backdrop" role="dialog" aria-modal="true" aria-label="Studio Lab Orchestrator">
      <div className="modal-card lab-modal-card">
        <div className="panel-header">
          <div>
            <h2>Studio Lab Orchestrator</h2>
            <p className="panel-subtitle">
              Load complete broadcast TV scenarios and inject live faults into virtual sources or
              external simulators.
            </p>
          </div>
          <button type="button" className="btn btn-secondary btn-sm" onClick={onClose}>
            Close
          </button>
        </div>

        {error && <p className="inline-error">{error}</p>}

        {applyFeedback && (
          <div className="compat-banner compat-banner-info">
            <strong>Applied '{applyFeedback.scenarioId}':</strong>{' '}
            {applyFeedback.devicesApplied} devices, {applyFeedback.edgesApplied} links,{' '}
            {applyFeedback.salvosApplied} salvos → topology <code className="mono">{applyFeedback.topologyId}</code>.
            {applyFeedback.warnings.length > 0 && (
              <div className="compat-suggestion">
                Warnings: {applyFeedback.warnings.join(' | ')}
              </div>
            )}
          </div>
        )}

        {faultFeedback && (
          <div
            className={`compat-banner ${
              faultFeedback.succeeded ? 'compat-banner-info' : 'compat-banner-error'
            }`}
          >
            <strong>[{faultFeedback.target}]</strong> {faultFeedback.message}
          </div>
        )}

        <div className="modal-grid">
          <div className="modal-section">
            <h3>Broadcast Scenarios ({scenarios.length})</h3>
            {loading ? (
              <p className="empty-state">Loading scenarios…</p>
            ) : scenarios.length === 0 ? (
              <p className="empty-state">No studio lab scenarios found.</p>
            ) : (
              <ul className="config-list">
                {scenarios.map((sc) => (
                  <li key={sc.id} className="lab-scenario-card">
                    <div className="device-item-top">
                      <strong>{sc.name}</strong>
                      <span className="badge badge-info">{sc.mode}</span>
                    </div>
                    <p className="blueprint-card-desc">{sc.description}</p>
                    <div className="device-meta mono">
                      <span>{sc.devices.length} devices</span>
                      <span>·</span>
                      <span>{sc.topologyEdges.length} links</span>
                      <span>·</span>
                      <span>{sc.salvos.length} salvos</span>
                    </div>
                    {sc.simulatorCommandHint && (
                      <code className="lab-cmd-hint mono">{sc.simulatorCommandHint}</code>
                    )}
                    <div className="config-actions">
                      <button
                        type="button"
                        className="btn btn-primary btn-sm"
                        disabled={!canAdmin || busy}
                        onClick={() => void handleApply(sc.id)}
                      >
                        {busy ? 'Applying…' : 'Apply Scenario'}
                      </button>
                    </div>
                  </li>
                ))}
              </ul>
            )}
          </div>

          <div className="modal-section">
            <h3>Live Fault Injection Console</h3>

            <div className="lab-fault-group">
              <h4>In-Process Virtual Signal Sources ({signalSources.length})</h4>
              {signalSources.length === 0 ? (
                <p className="muted" style={{ fontSize: '0.78rem', margin: 0 }}>
                  Apply a scenario to spawn virtual cameras/playout sources.
                </p>
              ) : (
                <ul className="config-list">
                  {signalSources.map((src) => (
                    <li key={src.id} className="lab-source-row">
                      <div>
                        <strong>{src.name}</strong>
                        <div className="device-meta mono">{src.id}</div>
                      </div>
                      <div className="inspector-actions">
                        <button
                          type="button"
                          className="btn btn-secondary btn-sm"
                          disabled={!canOperate || busy}
                          onClick={() => void handleFault(src.id, 'signal_present')}
                        >
                          Live
                        </button>
                        <button
                          type="button"
                          className="btn btn-secondary btn-sm"
                          disabled={!canOperate || busy}
                          onClick={() => void handleFault(src.id, 'signal_bars')}
                        >
                          Bars
                        </button>
                        <button
                          type="button"
                          className="btn btn-secondary btn-sm"
                          disabled={!canOperate || busy}
                          onClick={() => void handleFault(src.id, 'sync_lost')}
                        >
                          Sync Lost
                        </button>
                        <button
                          type="button"
                          className="btn btn-danger btn-sm"
                          disabled={!canOperate || busy}
                          onClick={() => void handleFault(src.id, 'signal_los')}
                        >
                          LOS
                        </button>
                      </div>
                    </li>
                  ))}
                </ul>
              )}
            </div>

            <div className="lab-fault-group">
              <h4>External Simulator Control (--control-port 8099)</h4>
              <label className="inspector-field">
                <span>Target Simulator Device ID</span>
                <input
                  type="text"
                  value={externalDeviceId}
                  onChange={(e) => setExternalDeviceId(e.target.value)}
                  placeholder="vh-40x40"
                />
              </label>
              <div className="inspector-actions">
                <button
                  type="button"
                  className="btn btn-danger btn-sm"
                  disabled={!canOperate || busy || !externalDeviceId.trim()}
                  onClick={() => void handleFault(externalDeviceId.trim(), 'drop_connection')}
                >
                  Drop TCP
                </button>
                <button
                  type="button"
                  className="btn btn-secondary btn-sm"
                  disabled={!canOperate || busy || !externalDeviceId.trim()}
                  onClick={() => void handleFault(externalDeviceId.trim(), 'resume')}
                >
                  Resume
                </button>
                <button
                  type="button"
                  className="btn btn-secondary btn-sm"
                  disabled={!canOperate || busy || !externalDeviceId.trim()}
                  onClick={() => void handleFault(externalDeviceId.trim(), 'latency', 400)}
                >
                  +400ms Latency
                </button>
                <button
                  type="button"
                  className="btn btn-secondary btn-sm"
                  disabled={!canOperate || busy || !externalDeviceId.trim()}
                  onClick={() => void handleFault(externalDeviceId.trim(), 'clear')}
                >
                  Clear Faults
                </button>
              </div>
            </div>
          </div>
        </div>
      </div>
    </div>
  );
}
