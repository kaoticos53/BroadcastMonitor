import type { AuthStatus, SignalRStatus } from '../../types/broadcast';

interface StatusBarProps {
  hubStatus: SignalRStatus;
  lastEventAt: string | null;
  lastError: string | null;
  activeAlarmsCount: number;
  criticalAlarmsCount: number;
  loading: boolean;
  authStatus?: AuthStatus | null;
  labAvailable?: boolean;
  onOpenLab?: () => void;
  onOpenWorkspaces?: () => void;
  onOpenMcrWall?: () => void;
  onRefresh: () => void;
  onOpenLogin?: () => void;
  onLogout?: () => void;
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
  authStatus,
  labAvailable,
  onOpenLab,
  onOpenWorkspaces,
  onOpenMcrWall,
  onRefresh,
  onOpenLogin,
  onLogout,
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

        {authStatus?.authEnabled && (
          authStatus.authenticated ? (
            <>
              <div className="pill">
                <span className="mono">{authStatus.username}</span>
                <span className="tag">{authStatus.role}</span>
              </div>
              {onLogout && (
                <button type="button" className="btn btn-secondary btn-sm" onClick={onLogout}>
                  Sign Out
                </button>
              )}
            </>
          ) : (
            onOpenLogin && (
              <button type="button" className="btn btn-primary btn-sm" onClick={onOpenLogin}>
                Sign In
              </button>
            )
          )
        )}

        {onOpenWorkspaces && (
          <button type="button" className="btn btn-secondary btn-sm" onClick={onOpenWorkspaces}>
            Proyectos / Configs
          </button>
        )}

        {onOpenMcrWall && (
          <button type="button" className="btn btn-secondary btn-sm" onClick={onOpenMcrWall}>
            MCR Wall
          </button>
        )}

        {labAvailable && onOpenLab && (
          <button type="button" className="btn btn-primary btn-sm" onClick={onOpenLab}>
            Studio Lab
          </button>
        )}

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
