import { useMemo, useState } from 'react';
import type { SimulatorWireLogEntry } from '../../types/broadcast';

interface ProtocolWireLogPanelProps {
  entries: SimulatorWireLogEntry[];
  paused: boolean;
  canOperate: boolean;
  onTogglePause: () => void;
  onClear: () => Promise<void>;
}

const DIRECTION_FILTERS = ['ALL', 'RX', 'TX', 'FAULT', 'SYS'] as const;
type DirectionFilter = (typeof DIRECTION_FILTERS)[number];

function formatTime(iso: string): string {
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return iso;
  return date.toISOString().slice(11, 23);
}

export function ProtocolWireLogPanel({
  entries,
  paused,
  canOperate,
  onTogglePause,
  onClear,
}: ProtocolWireLogPanelProps) {
  const [directionFilter, setDirectionFilter] = useState<DirectionFilter>('ALL');
  const [search, setSearch] = useState('');

  const filtered = useMemo(() => {
    const query = search.trim().toLowerCase();
    return entries.filter((entry) => {
      if (directionFilter !== 'ALL' && entry.direction.toUpperCase() !== directionFilter) {
        return false;
      }
      if (!query) return true;
      return (
        entry.summary.toLowerCase().includes(query) ||
        entry.remote.toLowerCase().includes(query) ||
        (entry.rawPreview ?? '').toLowerCase().includes(query)
      );
    });
  }, [entries, directionFilter, search]);

  return (
    <section className="panel sim-bench-card" aria-label="Protocol wire log">
      <div className="panel-header">
        <div>
          <h3>Wire Log (Protocol Inspector)</h3>
          <p className="panel-subtitle">
            {filtered.length} / {entries.length} frames {paused ? '· PAUSED' : '· LIVE'}
          </p>
        </div>
        <div className="sim-bench-toolbar">
          <div className="sim-filter-group" role="group" aria-label="Direction filter">
            {DIRECTION_FILTERS.map((dir) => (
              <button
                key={dir}
                type="button"
                className={`btn btn-sm ${directionFilter === dir ? 'btn-primary' : 'btn-secondary'}`}
                onClick={() => setDirectionFilter(dir)}
              >
                {dir}
              </button>
            ))}
          </div>
          <input
            type="search"
            className="sim-search-input"
            placeholder="Filter frames…"
            value={search}
            onChange={(e) => setSearch(e.target.value)}
            aria-label="Filter wire log"
          />
          <button type="button" className="btn btn-secondary btn-sm" onClick={onTogglePause}>
            {paused ? 'Resume' : 'Pause'}
          </button>
          <button
            type="button"
            className="btn btn-secondary btn-sm"
            disabled={!canOperate}
            onClick={() => void onClear()}
          >
            Clear
          </button>
        </div>
      </div>

      {filtered.length === 0 ? (
        <p className="empty-state">No protocol frames match the current filter.</p>
      ) : (
        <div className="wire-log-scroll">
          <table className="wire-log-table mono">
            <thead>
              <tr>
                <th>#</th>
                <th>Time</th>
                <th>Dir</th>
                <th>Remote</th>
                <th>Summary</th>
                <th>ms</th>
              </tr>
            </thead>
            <tbody>
              {filtered.map((entry) => {
                const dirClass = `wire-dir-${entry.direction.toLowerCase()}`;
                return (
                  <tr key={entry.seq} className={dirClass}>
                    <td>{entry.seq}</td>
                    <td>{formatTime(entry.timestamp)}</td>
                    <td>
                      <span className={`wire-dir-pill ${dirClass}`}>{entry.direction}</span>
                    </td>
                    <td>{entry.remote}</td>
                    <td>
                      <div>{entry.summary}</div>
                      {entry.rawPreview && (
                        <div className="wire-raw-preview">{entry.rawPreview}</div>
                      )}
                    </td>
                    <td>{entry.latencyMs !== undefined && entry.latencyMs !== null ? entry.latencyMs.toFixed(1) : '—'}</td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      )}
    </section>
  );
}
