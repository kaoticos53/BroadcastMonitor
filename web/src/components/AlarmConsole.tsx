import { useState } from 'react';
import type { Alarm, AlarmSeverity, AlarmState } from '../types/broadcast';

interface AlarmConsoleProps {
  alarms: Alarm[];
  selectedDeviceId: string | null;
  onAcknowledge: (alarmId: string) => Promise<void>;
}

const SEVERITY_CLASS: Record<AlarmSeverity, string> = {
  Critical: 'badge-critical',
  Warning: 'badge-warning',
  Ok: 'badge-connected',
  Unknown: 'badge-disconnected',
};

const STATE_CLASS: Record<AlarmState, string> = {
  Active: 'badge-critical',
  Acked: 'badge-warning',
  Cleared: 'badge-disconnected',
};

type FilterState = 'All' | AlarmState;

export function AlarmConsole({
  alarms,
  selectedDeviceId,
  onAcknowledge,
}: AlarmConsoleProps) {
  const [stateFilter, setStateFilter] = useState<FilterState>('All');
  const [onlySelectedDevice, setOnlySelectedDevice] = useState(false);
  const [ackingId, setAckingId] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  const filtered = alarms.filter((alarm) => {
    if (stateFilter !== 'All' && alarm.state !== stateFilter) return false;
    if (onlySelectedDevice && selectedDeviceId && alarm.deviceId !== selectedDeviceId) {
      return false;
    }
    return true;
  });

  const handleAck = async (alarmId: string) => {
    setError(null);
    setAckingId(alarmId);
    try {
      await onAcknowledge(alarmId);
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setAckingId(null);
    }
  };

  return (
    <section className="panel alarm-console">
      <div className="panel-header">
        <h2>Alarm Console ({filtered.length})</h2>
        <div className="alarm-controls">
          <div className="level-tabs" role="tablist" aria-label="Alarm state filters">
            {(['All', 'Active', 'Acked', 'Cleared'] as FilterState[]).map((filter) => (
              <button
                key={filter}
                type="button"
                role="tab"
                aria-selected={stateFilter === filter}
                className={`btn btn-sm ${stateFilter === filter ? 'btn-primary' : 'btn-secondary'}`}
                onClick={() => setStateFilter(filter)}
              >
                {filter}
              </button>
            ))}
          </div>
          {selectedDeviceId && (
            <label className="checkbox-inline">
              <input
                type="checkbox"
                checked={onlySelectedDevice}
                onChange={(e) => setOnlySelectedDevice(e.target.checked)}
              />
              Selected device only
            </label>
          )}
        </div>
      </div>

      {error && <p className="inline-error">{error}</p>}

      {filtered.length === 0 ? (
        <p className="empty-state">No alarms matching current filters.</p>
      ) : (
        <div className="table-wrap">
          <table>
            <thead>
              <tr>
                <th>Severity</th>
                <th>State</th>
                <th>Device</th>
                <th>Code</th>
                <th>Message</th>
                <th>Raised</th>
                <th>Ack / Cleared</th>
                <th>Action</th>
              </tr>
            </thead>
            <tbody>
              {filtered.map((alarm) => (
                <tr key={alarm.id}>
                  <td>
                    <span className={`badge ${SEVERITY_CLASS[alarm.severity]}`}>
                      {alarm.severity}
                    </span>
                  </td>
                  <td>
                    <span className={`badge ${STATE_CLASS[alarm.state]}`}>
                      {alarm.state}
                    </span>
                  </td>
                  <td className="mono">{alarm.deviceId}</td>
                  <td className="mono">{alarm.code}</td>
                  <td>{alarm.message}</td>
                  <td className="mono muted">{new Date(alarm.raisedAt).toLocaleTimeString()}</td>
                  <td className="mono muted">
                    {alarm.ackedBy ? `Ack: ${alarm.ackedBy}` : ''}
                    {alarm.ackedBy && alarm.clearedAt ? ' · ' : ''}
                    {alarm.clearedAt ? `Clr: ${new Date(alarm.clearedAt).toLocaleTimeString()}` : ''}
                    {!alarm.ackedBy && !alarm.clearedAt ? '—' : ''}
                  </td>
                  <td>
                    {alarm.state === 'Active' ? (
                      <button
                        type="button"
                        className="btn btn-secondary btn-sm"
                        disabled={ackingId === alarm.id}
                        onClick={() => void handleAck(alarm.id)}
                      >
                        {ackingId === alarm.id ? 'Acking…' : 'Acknowledge'}
                      </button>
                    ) : (
                      <span className="muted">—</span>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  );
}
