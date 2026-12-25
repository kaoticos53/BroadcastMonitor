import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { apiClient } from '../../services/apiClient';
import type {
  Alarm,
  AvailabilityMetricsReport,
  AvailabilityWindow,
  Crosspoint,
  DeviceSummary,
  Parameter,
  ResolvedPortLabel,
  RouterConfigurationSnapshot,
  RouterPort,
  SignalEssence,
  SwitcherState,
  UmdUpdate,
} from '../../types/broadcast';
import { MultiviewerWallPanel } from '../devices/MultiviewerWallPanel';
import { TopologyView } from '../topology/TopologyView';

type WallPreset = 'split' | 'topology' | 'alarms-mv';

interface McrWallViewProps {
  devices: DeviceSummary[];
  alarms: Alarm[];
  portsByDevice: Record<string, RouterPort[]>;
  crosspointsByDevice: Record<string, Crosspoint[]>;
  talliesByDevice: Record<string, UmdUpdate[]>;
  parametersByDevice: Record<string, Parameter[]>;
  routerConfigsByDevice: Record<string, RouterConfigurationSnapshot>;
  switcherByDevice: Record<string, SwitcherState>;
  signalEssencesByDevice: Record<string, SignalEssence[]>;
  resolvedPortLabelsByDevice?: Record<string, ResolvedPortLabel[]>;
  topologyUpdateSeq: number;
  signalEssenceSeq: number;
  alarmEventSeq: number;
  onHydrateLiveState: () => Promise<void>;
  onExit: () => void;
}

function formatDowntime(seconds: number): string {
  if (seconds <= 0) return '0s';
  const h = Math.floor(seconds / 3600);
  const m = Math.floor((seconds % 3600) / 60);
  const s = Math.floor(seconds % 60);
  if (h > 0) return `${h}h ${m}m`;
  if (m > 0) return `${m}m ${s}s`;
  return `${s}s`;
}

export function McrWallView({
  devices,
  alarms,
  portsByDevice,
  crosspointsByDevice,
  talliesByDevice,
  parametersByDevice,
  routerConfigsByDevice,
  switcherByDevice,
  signalEssencesByDevice,
  resolvedPortLabelsByDevice,
  topologyUpdateSeq,
  signalEssenceSeq,
  alarmEventSeq,
  onHydrateLiveState,
  onExit,
}: McrWallViewProps) {
  const [preset, setPreset] = useState<WallPreset>('split');
  const [slaWindow, setSlaWindow] = useState<AvailabilityWindow>('24h');
  const [availability, setAvailability] = useState<AvailabilityMetricsReport | null>(null);
  const [clock, setClock] = useState(() => new Date());
  const [barVisible, setBarVisible] = useState(true);
  const [isFullscreen, setIsFullscreen] = useState(() => Boolean(document.fullscreenElement));
  const hideTimerRef = useRef<number | null>(null);

  const loadAvailability = useCallback(async (win: AvailabilityWindow) => {
    try {
      const report = await apiClient.getAvailabilityMetrics(win);
      setAvailability(report);
    } catch {
      // Keep last known SLA snapshot on transient network hiccup.
    }
  }, []);

  useEffect(() => {
    void onHydrateLiveState();
  }, [onHydrateLiveState]);

  useEffect(() => {
    void loadAvailability(slaWindow);
    const interval = window.setInterval(() => {
      void loadAvailability(slaWindow);
    }, 30000);
    return () => window.clearInterval(interval);
  }, [slaWindow, alarmEventSeq, loadAvailability]);

  useEffect(() => {
    const timer = window.setInterval(() => setClock(new Date()), 1000);
    return () => window.clearInterval(timer);
  }, []);

  const revealBar = useCallback(() => {
    setBarVisible(true);
    if (hideTimerRef.current !== null) {
      window.clearTimeout(hideTimerRef.current);
    }
    hideTimerRef.current = window.setTimeout(() => {
      setBarVisible(false);
    }, 5000);
  }, []);

  useEffect(() => {
    revealBar();
    const onMove = () => revealBar();
    window.addEventListener('mousemove', onMove);
    return () => {
      window.removeEventListener('mousemove', onMove);
      if (hideTimerRef.current !== null) {
        window.clearTimeout(hideTimerRef.current);
      }
    };
  }, [revealBar]);

  const toggleFullscreen = useCallback(async () => {
    try {
      if (document.fullscreenElement) {
        await document.exitFullscreen();
      } else {
        await document.documentElement.requestFullscreen();
      }
    } catch {
      // Browser may block fullscreen outside user gesture.
    }
  }, []);

  useEffect(() => {
    const onFsChange = () => setIsFullscreen(Boolean(document.fullscreenElement));
    const onKeyDown = (e: KeyboardEvent) => {
      const target = e.target as HTMLElement | null;
      if (
        target &&
        (target.tagName === 'INPUT' || target.tagName === 'TEXTAREA' || target.tagName === 'SELECT')
      ) {
        return;
      }

      if (e.key === 'f' || e.key === 'F') {
        e.preventDefault();
        void toggleFullscreen();
      } else if (e.key === 'Escape' && !document.fullscreenElement) {
        onExit();
      }
    };

    document.addEventListener('fullscreenchange', onFsChange);
    window.addEventListener('keydown', onKeyDown);
    return () => {
      document.removeEventListener('fullscreenchange', onFsChange);
      window.removeEventListener('keydown', onKeyDown);
    };
  }, [toggleFullscreen, onExit]);

  const activeAlarms = useMemo(
    () =>
      alarms
        .filter((a) => a.state === 'Active')
        .sort((a, b) => {
          const rank = (s: Alarm['severity']) => (s === 'Critical' ? 3 : s === 'Warning' ? 2 : s === 'Unknown' ? 1 : 0);
          return rank(b.severity) - rank(a.severity);
        }),
    [alarms],
  );

  const criticalCount = activeAlarms.filter((a) => a.severity === 'Critical').length;
  const warningCount = activeAlarms.filter((a) => a.severity === 'Warning').length;
  const noopAsync = useCallback(async () => {}, []);
  const noopInspect = useCallback(() => {}, []);

  return (
    <div className="mcr-wall-shell">
      <header className={`mcr-wall-topbar ${barVisible ? 'mcr-wall-topbar-visible' : 'mcr-wall-topbar-hidden'}`}>
        <div className="mcr-wall-brand">
          <span className="brand-dot" aria-hidden="true" />
          <strong>MCR WALL</strong>
          <span className="mcr-wall-clock mono">{clock.toLocaleTimeString()}</span>
          <span
            className={`pill ${
              (availability?.overallUptimePercent ?? 100) >= 99.5
                ? 'pill-ok'
                : (availability?.overallUptimePercent ?? 100) >= 95
                  ? 'pill-warning'
                  : 'pill-critical'
            }`}
          >
            SLA {slaWindow}: {(availability?.overallUptimePercent ?? 100).toFixed(2)}%
          </span>
        </div>

        <div className="mcr-wall-controls">
          <div className="mcr-wall-presets" role="group" aria-label="Wall layout presets">
            <button
              type="button"
              className={`btn btn-sm ${preset === 'split' ? 'btn-primary' : 'btn-secondary'}`}
              onClick={() => setPreset('split')}
            >
              Split Flow + MV
            </button>
            <button
              type="button"
              className={`btn btn-sm ${preset === 'topology' ? 'btn-primary' : 'btn-secondary'}`}
              onClick={() => setPreset('topology')}
            >
              Full Topology
            </button>
            <button
              type="button"
              className={`btn btn-sm ${preset === 'alarms-mv' ? 'btn-primary' : 'btn-secondary'}`}
              onClick={() => setPreset('alarms-mv')}
            >
              Alarms + MV
            </button>
          </div>

          <select
            aria-label="SLA window"
            className="rec-select"
            value={slaWindow}
            onChange={(e) => setSlaWindow(e.target.value as AvailabilityWindow)}
          >
            <option value="1h">1h</option>
            <option value="24h">24h</option>
            <option value="7d">7d</option>
          </select>

          <button type="button" className="btn btn-secondary btn-sm" onClick={() => void toggleFullscreen()}>
            {isFullscreen ? 'Exit Fullscreen (F)' : 'Fullscreen (F)'}
          </button>

          <button type="button" className="btn btn-secondary btn-sm" onClick={onExit}>
            Exit MCR Wall
          </button>
        </div>
      </header>

      <section className="mcr-wall-sla-strip" aria-label="Device SLA availability">
        {(availability?.devices ?? []).map((item) => {
          const level = item.uptimePercent >= 99.5 ? 'ok' : item.uptimePercent >= 95 ? 'warn' : 'crit';
          return (
            <div key={item.deviceId} className={`mcr-sla-card mcr-sla-${level}`}>
              <div className="mcr-sla-head">
                <span className={`dot dot-${item.connectionState === 'Connected' ? 'connected' : 'disconnected'}`} />
                <span className="mcr-sla-name">{item.deviceName}</span>
              </div>
              <div className="mcr-sla-value mono">{item.uptimePercent.toFixed(2)}%</div>
              <div className="mcr-sla-meta">
                Down: {formatDowntime(item.downtimeSeconds)} · Crit: {item.criticalAlarmCount}
              </div>
            </div>
          );
        })}
      </section>

      <main className={`mcr-wall-stage mcr-wall-preset-${preset}`}>
        {(preset === 'split' || preset === 'topology') && (
          <div className="mcr-wall-pane">
            <TopologyView
              devices={devices}
              alarms={alarms}
              portsByDevice={portsByDevice}
              crosspointsByDevice={crosspointsByDevice}
              talliesByDevice={talliesByDevice}
              parametersByDevice={parametersByDevice}
              routerConfigsByDevice={routerConfigsByDevice}
              authStatus={null}
              kioskMode
              topologyUpdateSeq={topologyUpdateSeq}
              signalEssenceSeq={signalEssenceSeq}
              onInspectDevice={noopInspect}
              onHydrateLiveState={onHydrateLiveState}
            />
          </div>
        )}

        {preset === 'alarms-mv' && (
          <div className="mcr-wall-pane mcr-wall-alarms-board panel">
            <div className="panel-header">
              <h2>Active Alarms ({activeAlarms.length})</h2>
              <span className={`pill ${criticalCount > 0 ? 'pill-critical' : warningCount > 0 ? 'pill-warning' : 'pill-ok'}`}>
                {criticalCount} CRIT · {warningCount} WARN
              </span>
            </div>
            {activeAlarms.length === 0 ? (
              <p className="empty-state">All systems nominal — no active alarms.</p>
            ) : (
              <div className="table-wrap">
                <table>
                  <thead>
                    <tr>
                      <th>Severity</th>
                      <th>Device</th>
                      <th>Code</th>
                      <th>Message</th>
                      <th>Raised</th>
                    </tr>
                  </thead>
                  <tbody>
                    {activeAlarms.map((alarm) => (
                      <tr key={alarm.id}>
                        <td>
                          <span className={`badge ${alarm.severity === 'Critical' ? 'badge-critical' : 'badge-warning'}`}>
                            {alarm.severity}
                          </span>
                        </td>
                        <td className="mono">{alarm.deviceId}</td>
                        <td className="mono">{alarm.code}</td>
                        <td>{alarm.message}</td>
                        <td className="mono muted">{new Date(alarm.raisedAt).toLocaleTimeString()}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </div>
        )}

        {(preset === 'split' || preset === 'alarms-mv') && (
          <div className="mcr-wall-pane">
            <MultiviewerWallPanel
              devices={devices}
              talliesByDevice={talliesByDevice}
              portsByDevice={portsByDevice}
              crosspointsByDevice={crosspointsByDevice}
              switcherByDevice={switcherByDevice}
              signalEssencesByDevice={signalEssencesByDevice}
              resolvedPortLabelsByDevice={resolvedPortLabelsByDevice}
              canOperate={false}
              onSendTally={noopAsync}
            />
          </div>
        )}
      </main>

      <footer
        className={`mcr-wall-ticker ${
          criticalCount > 0
            ? 'mcr-ticker-critical'
            : warningCount > 0
              ? 'mcr-ticker-warning'
              : 'mcr-ticker-ok'
        }`}
      >
        <span className="mcr-ticker-badge">
          {criticalCount > 0
            ? `${criticalCount} CRITICAL`
            : warningCount > 0
              ? `${warningCount} WARNING`
              : 'ALL SYSTEMS NOMINAL'}
        </span>
        <div className="mcr-ticker-stream">
          {activeAlarms.length === 0 ? (
            <span>Monitoring {devices.length} broadcast devices in real time.</span>
          ) : (
            activeAlarms.slice(0, 6).map((a) => (
              <span key={a.id} className="mcr-ticker-item">
                <strong>[{a.severity.toUpperCase()}]</strong> {a.deviceId} · {a.code}: {a.message}
              </span>
            ))
          )}
        </div>
      </footer>
    </div>
  );
}
