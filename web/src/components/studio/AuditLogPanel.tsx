import { useCallback, useEffect, useState } from 'react';
import { apiClient } from '../../services/apiClient';
import type { AuditLogEntry } from '../../types/broadcast';

export function AuditLogPanel() {
  const [entries, setEntries] = useState<AuditLogEntry[]>([]);
  const [actionFilter, setActionFilter] = useState('');
  const [actorFilter, setActorFilter] = useState('');
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const loadLogs = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const data = await apiClient.getAuditLogs({
        action: actionFilter.trim() || undefined,
        actor: actorFilter.trim() || undefined,
        limit: 200,
      });
      setEntries(data);
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setLoading(false);
    }
  }, [actionFilter, actorFilter]);

  useEffect(() => {
    void loadLogs();
  }, [loadLogs]);

  return (
    <section className="panel">
      <div className="panel-header">
        <div>
          <h2>Audit Log</h2>
          <p className="panel-subtitle">
            Traceability for route takes, locks, acknowledgements, salvos, topology, and config changes
          </p>
        </div>
        <div className="alarm-controls">
          <input
            type="search"
            value={actionFilter}
            onChange={(e) => setActionFilter(e.target.value)}
            placeholder="Filter action (e.g. ROUTE_TAKE)"
            aria-label="Filter action"
          />
          <input
            type="search"
            value={actorFilter}
            onChange={(e) => setActorFilter(e.target.value)}
            placeholder="Filter actor"
            aria-label="Filter actor"
          />
          <button
            type="button"
            className="btn btn-secondary btn-sm"
            onClick={() => void loadLogs()}
            disabled={loading}
          >
            {loading ? 'Loading…' : 'Refresh'}
          </button>
        </div>
      </div>

      {error && <p className="inline-error">{error}</p>}

      {entries.length === 0 ? (
        <p className="empty-state">No audit entries match the current filter.</p>
      ) : (
        <div className="table-wrap">
          <table>
            <thead>
              <tr>
                <th>Timestamp</th>
                <th>Actor</th>
                <th>Role</th>
                <th>Action</th>
                <th>Target</th>
                <th>Details</th>
                <th>Status</th>
              </tr>
            </thead>
            <tbody>
              {entries.map((entry) => (
                <tr key={entry.id}>
                  <td className="mono">{new Date(entry.timestamp).toLocaleString()}</td>
                  <td className="mono">{entry.actor}</td>
                  <td>
                    <span className="tag">{entry.role}</span>
                  </td>
                  <td className="mono">{entry.action}</td>
                  <td className="mono">{entry.targetId}</td>
                  <td className="muted">{entry.details ?? '—'}</td>
                  <td>
                    <span className={`badge ${entry.succeeded ? 'badge-connected' : 'badge-critical'}`}>
                      {entry.succeeded ? 'OK' : 'Failed'}
                    </span>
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
