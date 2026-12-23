import { useCallback, useEffect, useRef, useState } from 'react';
import { apiClient } from '../../services/apiClient';
import type {
  AuthStatus,
  SimulatorDaemonInstance,
  SimulatorDaemonStatus,
  SimulatorFaultPayload,
  SimulatorWireLogEntry,
} from '../../types/broadcast';
import { HyperDeckFrontPanel } from './HyperDeckFrontPanel';
import { NmosEmberFrontPanel } from './NmosEmberFrontPanel';
import { ProtocolWireLogPanel } from './ProtocolWireLogPanel';
import { SimulatorFaultBar } from './SimulatorFaultBar';
import { SnmpAgentFrontPanel } from './SnmpAgentFrontPanel';
import { TslUmdFrontPanel } from './TslUmdFrontPanel';
import { VideohubFrontPanel } from './VideohubFrontPanel';

interface SimulatorBenchViewProps {
  authStatus: AuthStatus | null;
  initialDeviceId?: string | null;
  popOutMode?: boolean;
  onExitPopOut?: () => void;
}

export function SimulatorBenchView({
  authStatus,
  initialDeviceId = null,
  popOutMode = false,
  onExitPopOut,
}: SimulatorBenchViewProps) {
  const [status, setStatus] = useState<SimulatorDaemonStatus>({ available: false, instances: [] });
  const [selectedId, setSelectedId] = useState<string | null>(initialDeviceId);
  const [instanceState, setInstanceState] = useState<Record<string, unknown>>({});
  const [wireEntries, setWireEntries] = useState<SimulatorWireLogEntry[]>([]);
  const [wirePaused, setWirePaused] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const lastSeqRef = useRef(0);

  const canOperate =
    !authStatus?.authEnabled || authStatus.role === 'Operator' || authStatus.role === 'Admin';

  useEffect(() => {
    if (initialDeviceId) {
      setSelectedId(initialDeviceId);
    }
  }, [initialDeviceId]);

  const refreshStatus = useCallback(async () => {
    try {
      const next = await apiClient.getSimulators();
      setStatus(next);
      setSelectedId((prev) => {
        if (prev && next.instances.some((i) => i.id === prev)) return prev;
        return next.instances[0]?.id ?? null;
      });
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    }
  }, []);

  useEffect(() => {
    void refreshStatus();
    const timer = window.setInterval(() => {
      if (!document.hidden) {
        void refreshStatus();
      }
    }, 2000);
    return () => window.clearInterval(timer);
  }, [refreshStatus]);

  useEffect(() => {
    lastSeqRef.current = 0;
    setWireEntries([]);
    setInstanceState({});
  }, [selectedId]);

  const refreshSelected = useCallback(async () => {
    if (!selectedId || !status.available) return;
    try {
      const nextState = await apiClient.getSimulatorState(selectedId);
      setInstanceState(nextState);
      if (!wirePaused) {
        const page = await apiClient.getSimulatorWireLog(selectedId, lastSeqRef.current, 100);
        if (page.entries.length > 0) {
          lastSeqRef.current = page.latestSeq;
          setWireEntries((prev) => [...prev, ...page.entries].slice(-200));
        }
      }
    } catch {
      // Transient polling error.
    }
  }, [selectedId, status.available, wirePaused]);

  useEffect(() => {
    if (!selectedId || !status.available) return;
    void refreshSelected();
    const timer = window.setInterval(() => {
      if (!document.hidden) {
        void refreshSelected();
      }
    }, 1000);
    return () => window.clearInterval(timer);
  }, [selectedId, status.available, refreshSelected]);

  const selectedInstance: SimulatorDaemonInstance | null =
    status.instances.find((i) => i.id === selectedId) ?? null;

  const handleAction = async (payload: Record<string, unknown>) => {
    if (!selectedId) return;
    setError(null);
    try {
      await apiClient.executeSimulatorAction(selectedId, payload);
      await refreshSelected();
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    }
  };

  const handleFault = async (payload: SimulatorFaultPayload) => {
    if (!selectedId) return;
    setError(null);
    try {
      await apiClient.applySimulatorFault(selectedId, payload);
      await refreshStatus();
      await refreshSelected();
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    }
  };

  const handleClearWireLog = async () => {
    if (!selectedId) return;
    setError(null);
    try {
      await apiClient.clearSimulatorWireLog(selectedId);
      setWireEntries([]);
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    }
  };

  const handlePopOut = () => {
    const query = selectedId
      ? `?view=simulators&device=${encodeURIComponent(selectedId)}`
      : '?view=simulators';
    window.open(query, '_blank', 'noopener,noreferrer');
  };

  const renderFrontPanel = () => {
    if (!selectedInstance) return null;
    switch (selectedInstance.protocol) {
      case 'TslUmd':
        return <TslUmdFrontPanel state={instanceState} canOperate={canOperate} onAction={handleAction} />;
      case 'Videohub':
        return <VideohubFrontPanel state={instanceState} canOperate={canOperate} onAction={handleAction} />;
      case 'HyperDeck':
        return <HyperDeckFrontPanel state={instanceState} canOperate={canOperate} onAction={handleAction} />;
      case 'Snmp':
        return <SnmpAgentFrontPanel state={instanceState} canOperate={canOperate} onAction={handleAction} />;
      default:
        return (
          <NmosEmberFrontPanel
            protocol={selectedInstance.protocol}
            state={instanceState}
            canOperate={canOperate}
            onAction={handleAction}
          />
        );
    }
  };

  return (
    <div className={`sim-bench-layout ${popOutMode ? 'sim-bench-popout' : ''}`}>
      <aside className="panel sim-bench-sidebar">
        <div className="panel-header">
          <div>
            <h2>Simulator Bench</h2>
            <p className="panel-subtitle">
              {status.available ? `${status.instances.length} active instance(s)` : 'Daemon offline'}
            </p>
          </div>
          <div className="config-actions">
            {!popOutMode && (
              <button type="button" className="btn btn-secondary btn-sm" onClick={handlePopOut}>
                Pop-Out Window
              </button>
            )}
            {popOutMode && onExitPopOut && (
              <button type="button" className="btn btn-secondary btn-sm" onClick={onExitPopOut}>
                Main App
              </button>
            )}
          </div>
        </div>

        {!status.available && (
          <p className="inline-error">
            Simulator daemon is offline (expected on http://127.0.0.1:8099). Start it with <code>.\run.ps1</code> or <code>dotnet run --project tools/Broadcast.Simulators -- --daemon --control-port 8099</code>.
          </p>
        )}

        {error && <p className="inline-error">{error}</p>}

        {status.instances.length === 0 ? (
          <p className="empty-state">
            No protocol simulators running yet. Open <strong>Manage Devices</strong> and switch any device to <strong>Simulated</strong> mode.
          </p>
        ) : (
          <ul className="config-list">
            {status.instances.map((inst) => (
              <li
                key={inst.id}
                className={`config-item sim-instance-item ${selectedId === inst.id ? 'selected' : ''}`}
                onClick={() => setSelectedId(inst.id)}
              >
                <div>
                  <div className="device-item-top">
                    <strong>{inst.id}</strong>
                    <span className={`badge ${inst.isListening ? 'badge-connected' : 'badge-critical'}`}>
                      {inst.isListening ? 'Listening' : 'Dropped'}
                    </span>
                  </div>
                  <div className="device-meta mono">
                    <span>{inst.protocol}</span>
                    <span>•</span>
                    <span>{inst.bindAddress}:{inst.port}</span>
                    {inst.extraLatencyMs > 0 && <span>+{inst.extraLatencyMs}ms</span>}
                    {inst.forceNak && <span className="badge badge-warning">NAK</span>}
                    {inst.timeoutNoAck && <span className="badge badge-critical">TIMEOUT</span>}
                  </div>
                </div>
              </li>
            ))}
          </ul>
        )}
      </aside>

      <div className="sim-bench-main">
        {selectedInstance ? (
          <>
            <SimulatorFaultBar
              instance={selectedInstance}
              canOperate={canOperate}
              onApplyFault={handleFault}
            />
            {renderFrontPanel()}
            <ProtocolWireLogPanel
              entries={wireEntries}
              paused={wirePaused}
              canOperate={canOperate}
              onTogglePause={() => setWirePaused((p) => !p)}
              onClear={handleClearWireLog}
            />
          </>
        ) : (
          <section className="panel sim-bench-card">
            <p className="empty-state">Select a running protocol simulator to inspect its front panel and Wire Log.</p>
          </section>
        )}
      </div>
    </div>
  );
}
