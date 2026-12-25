import { useCallback, useEffect, useState } from 'react';
import { apiClient } from '../../services/apiClient';
import type {
  AlarmSeverity,
  AuthStatus,
  NotificationChannelDto,
  NotificationChannelKind,
  NotificationDeliveryResult,
} from '../../types/broadcast';

interface NotificationsPanelProps {
  authStatus: AuthStatus | null;
}

const KINDS: NotificationChannelKind[] = [
  'Slack',
  'Teams',
  'Discord',
  'WebhookGeneric',
  'SyslogUdp',
];

const SEVERITIES: AlarmSeverity[] = ['Warning', 'Critical', 'Unknown', 'Ok'];

export function NotificationsPanel({ authStatus }: NotificationsPanelProps) {
  const isAdmin = !authStatus?.authEnabled || authStatus.role === 'Admin';
  const [channels, setChannels] = useState<NotificationChannelDto[]>([]);
  const [loading, setLoading] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [testResult, setTestResult] = useState<NotificationDeliveryResult | null>(null);

  const [editingId, setEditingId] = useState<string | null>(null);
  const [name, setName] = useState('');
  const [kind, setKind] = useState<NotificationChannelKind>('Slack');
  const [target, setTarget] = useState('');
  const [port, setPort] = useState<number>(514);
  const [minSeverity, setMinSeverity] = useState<AlarmSeverity>('Warning');
  const [suppressDownstream, setSuppressDownstream] = useState(true);
  const [cooldownSeconds, setCooldownSeconds] = useState(30);
  const [enabled, setEnabled] = useState(true);

  const loadChannels = useCallback(async () => {
    if (!isAdmin) return;
    setLoading(true);
    setError(null);
    try {
      setChannels(await apiClient.getNotificationChannels());
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setLoading(false);
    }
  }, [isAdmin]);

  useEffect(() => {
    void loadChannels();
  }, [loadChannels]);

  const resetForm = () => {
    setEditingId(null);
    setName('');
    setKind('Slack');
    setTarget('');
    setPort(514);
    setMinSeverity('Warning');
    setSuppressDownstream(true);
    setCooldownSeconds(30);
    setEnabled(true);
  };

  const startEdit = (ch: NotificationChannelDto) => {
    setEditingId(ch.id);
    setName(ch.name);
    setKind(ch.kind);
    setTarget('');
    setPort(ch.port ?? 514);
    setMinSeverity(ch.minSeverity);
    setSuppressDownstream(ch.suppressDownstream);
    setCooldownSeconds(ch.cooldownSeconds);
    setEnabled(ch.enabled);
    setTestResult(null);
  };

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    setTestResult(null);
    try {
      const payload = {
        id: editingId,
        name: name.trim(),
        kind,
        targetUrlOrHost: target.trim() || null,
        port: kind === 'SyslogUdp' ? port : null,
        minSeverity,
        suppressDownstream,
        cooldownSeconds,
        enabled,
      };
      if (editingId) {
        await apiClient.updateNotificationChannel(editingId, payload);
      } else {
        await apiClient.createNotificationChannel(payload);
      }
      resetForm();
      await loadChannels();
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusy(false);
    }
  };

  const handleDelete = async (id: string) => {
    setBusy(true);
    setError(null);
    try {
      await apiClient.deleteNotificationChannel(id);
      if (editingId === id) resetForm();
      await loadChannels();
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusy(false);
    }
  };

  const handleTest = async (id: string) => {
    setBusy(true);
    setError(null);
    setTestResult(null);
    try {
      const res = await apiClient.testNotificationChannel(id);
      setTestResult(res);
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusy(false);
    }
  };

  if (!isAdmin) {
    return (
      <section className="panel notifications-panel">
        <div className="panel-header">
          <h2>Alarm Notifications &amp; Correlation</h2>
        </div>
        <p className="panel-subtitle">Administrator privileges are required to manage notification channels.</p>
      </section>
    );
  }

  return (
    <section className="panel notifications-panel">
      <div className="panel-header">
        <div>
          <h2>Alarm Notifications &amp; Root-Cause Correlation</h2>
          <p className="panel-subtitle">
            Webhook / Slack / Teams / Discord / Syslog RFC 5424 with downstream suppression and anti-flapping cooldown.
          </p>
        </div>
        <button type="button" className="btn btn-secondary btn-sm" onClick={() => void loadChannels()} disabled={loading}>
          {loading ? 'Refreshing…' : 'Refresh'}
        </button>
      </div>

      {error && <div className="banner-error">{error}</div>}
      {testResult && (
        <div className={`auto-test-banner ${testResult.succeeded ? 'auto-ok' : 'auto-fail'}`}>
          <strong>{testResult.succeeded ? 'Test delivered' : 'Test failed'}</strong>
          {testResult.message ? ` — ${testResult.message}` : ''} ({new Date(testResult.deliveredAt).toLocaleTimeString()})
        </div>
      )}

      <form className="notif-form" onSubmit={(e) => void handleSubmit(e)}>
        <div className="notif-form-grid">
          <label>
            Name
            <input type="text" required value={name} onChange={(e) => setName(e.target.value)} placeholder="MCR Slack Alerts" />
          </label>
          <label>
            Channel Kind
            <select value={kind} onChange={(e) => setKind(e.target.value as NotificationChannelKind)}>
              {KINDS.map((k) => <option key={k} value={k}>{k}</option>)}
            </select>
          </label>
          <label>
            {kind === 'SyslogUdp' ? 'Syslog Host' : 'Webhook URL'}
            <input
              type="text"
              required={!editingId}
              value={target}
              onChange={(e) => setTarget(e.target.value)}
              placeholder={editingId ? 'Leave blank to keep stored secret' : kind === 'SyslogUdp' ? 'syslog.local' : 'https://hooks.slack.com/...'}
            />
          </label>
          {kind === 'SyslogUdp' && (
            <label>
              UDP Port
              <input type="number" min={1} max={65535} value={port} onChange={(e) => setPort(Number(e.target.value))} />
            </label>
          )}
          <label>
            Min Severity
            <select value={minSeverity} onChange={(e) => setMinSeverity(e.target.value as AlarmSeverity)}>
              {SEVERITIES.map((s) => <option key={s} value={s}>{s}</option>)}
            </select>
          </label>
          <label>
            Cooldown (s)
            <input type="number" min={0} value={cooldownSeconds} onChange={(e) => setCooldownSeconds(Number(e.target.value))} />
          </label>
        </div>
        <div className="notif-form-actions">
          <label className="auto-checkbox">
            <input type="checkbox" checked={suppressDownstream} onChange={(e) => setSuppressDownstream(e.target.checked)} />
            Suppress downstream alarms (root-cause correlation)
          </label>
          <label className="auto-checkbox">
            <input type="checkbox" checked={enabled} onChange={(e) => setEnabled(e.target.checked)} />
            Enabled
          </label>
          <div className="notif-btn-group">
            {editingId && (
              <button type="button" className="btn btn-secondary btn-sm" onClick={resetForm}>
                Cancel
              </button>
            )}
            <button type="submit" className="btn btn-primary btn-sm" disabled={busy}>
              {editingId ? 'Update Channel' : 'Add Channel'}
            </button>
          </div>
        </div>
      </form>

      <div className="table-wrap">
        <table>
          <thead>
            <tr>
              <th>Name</th>
              <th>Kind</th>
              <th>Masked Target</th>
              <th>Min Severity</th>
              <th>Suppress Downstream</th>
              <th>Cooldown</th>
              <th>Status</th>
              <th>Actions</th>
            </tr>
          </thead>
          <tbody>
            {channels.length === 0 ? (
              <tr>
                <td colSpan={8} className="empty-state">No notification channels configured.</td>
              </tr>
            ) : channels.map((ch) => (
              <tr key={ch.id}>
                <td><strong>{ch.name}</strong></td>
                <td><span className="pill pill-muted">{ch.kind}</span></td>
                <td className="mono">{ch.maskedTarget}{ch.port ? `:${ch.port}` : ''}</td>
                <td>{ch.minSeverity}</td>
                <td>{ch.suppressDownstream ? 'Yes' : 'No'}</td>
                <td className="mono">{ch.cooldownSeconds}s</td>
                <td>
                  <span className={`pill ${ch.enabled ? 'pill-ok' : 'pill-muted'}`}>
                    {ch.enabled ? 'Enabled' : 'Disabled'}
                  </span>
                </td>
                <td className="notif-row-actions">
                  <button type="button" className="btn btn-secondary btn-sm" disabled={busy} onClick={() => void handleTest(ch.id)}>
                    Send Test
                  </button>
                  <button type="button" className="btn btn-secondary btn-sm" disabled={busy} onClick={() => startEdit(ch)}>
                    Edit
                  </button>
                  <button type="button" className="btn btn-secondary btn-sm" disabled={busy} onClick={() => void handleDelete(ch.id)}>
                    Delete
                  </button>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </section>
  );
}
