import type { SignalRStatus } from '../types/broadcast';

interface StatusBarProps {
  hubStatus: SignalRStatus;
  lastEventAt: string | null;
  lastError: string | null;
  activeAlarmsCount: number;
  criticalAlarmsCount: number;
  loading: boolean;
  onRefresh: () => void;
}

const HUB_LABELS: Record<SignalRStatus, string> = {
  connected: 'SignalR Connected',
  connecting: 'SignalR Connecting…',
  reconnecting: 'SignalR Reconnecting…',
  disconnected: 'SignalR Disconnected',
};

function formatTime(iso: string | null): string {
  if (!iso) return '—';
  const date = new Date(iso);
  return Number.isNaN(date.getTime()) ? iso : date.toLocaleTimeString();
}

export function StatusBar({
  hubStatus,
  lastEventAt,
  lastError,
  activeAlarmsCount,
  criticalAlarmsCount,
  loading,
  onRefresh,
}: StatusBarProps) {
  return (
    <header className="status-bar">
      <div className="brand">
        <span className="brand-dot" aria-hidden="true" />
        <div>
          <h1>BroadcastMonitor</h1>
          <p className="subtitle">MCR Control &amp; Real-Time Telemetry</p>
        </div>
      </div>

      <div className="status-metrics">
        <div
          className={`pill pill-hub pill-${hubStatus}`}
          title={lastError ?? HUB_LABELS[hubStatus]}
        >
          <span className="dot" aria-hidden="true" />
          <span>{HUB_LABELS[hubStatus]}</span>
        </div>

        <div
          className={`pill ${criticalAlarmsCount > 0 ? 'pill-critical' : activeAlarmsCount > 0 ? 'pill-warning' : 'pill-ok'}`}
        >
          <span>
            Active Alarms: <strong>{activeAlarmsCount}</strong>
            {criticalAlarmsCount > 0 ? ` (${criticalAlarmsCount} crit)` : ''}
          </span>
        </div>

        <div className="pill pill-muted">
          <span>Last event: {formatTime(lastEventAt)}</span>
        </div>

        <button
          type="button"
          className="btn btn-secondary"
          onClick={onRefresh}
          disabled={loading}
        >
          {loading ? 'Refreshing…' : 'Refresh'}
        </button>
      </div>
    </header>
  );
}
