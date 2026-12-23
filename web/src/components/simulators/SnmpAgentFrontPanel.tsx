import { useState } from 'react';

interface SnmpMetricRow {
  id: string;
  name: string;
  oid: string;
  index: number;
  dataType: string;
  unit?: string | null;
  value: unknown;
}

interface SnmpTrapRow {
  trapOid: string;
  alarmCode: string;
  severity: string;
  messageTemplate: string;
}

interface SnmpAgentFrontPanelProps {
  state: Record<string, unknown>;
  canOperate: boolean;
  onAction: (payload: Record<string, unknown>) => Promise<void>;
}

export function SnmpAgentFrontPanel({ state, canOperate, onAction }: SnmpAgentFrontPanelProps) {
  const profileId = String(state.profileId ?? 'snmp-profile');
  const community = String(state.community ?? 'public');
  const trapTargetHost = String(state.trapTargetHost ?? '127.0.0.1');
  const trapTargetPort = Number(state.trapTargetPort ?? 162);
  const requestCount = Number(state.requestCount ?? 0);
  const metrics = Array.isArray(state.metrics) ? (state.metrics as SnmpMetricRow[]) : [];
  const traps = Array.isArray(state.traps) ? (state.traps as SnmpTrapRow[]) : [];

  const [drafts, setDrafts] = useState<Record<string, string>>({});

  return (
    <section className="panel sim-bench-card" aria-label="SNMP agent front panel">
      <div className="panel-header">
        <div>
          <h3>{profileId}</h3>
          <p className="panel-subtitle mono">
            community={community} · trap={trapTargetHost}:{trapTargetPort} · requests={requestCount}
          </p>
        </div>
      </div>

      {traps.length > 0 && (
        <div className="sim-pill-row">
          {traps.map((trap) => (
            <div key={trap.trapOid} className="sim-trap-chip">
              <span className="mono">{trap.alarmCode}</span>
              <button
                type="button"
                className="btn btn-secondary btn-sm"
                disabled={!canOperate}
                onClick={() => void onAction({ action: 'send_trap', trapId: trap.alarmCode })}
              >
                Fire Trap
              </button>
            </div>
          ))}
        </div>
      )}

      {metrics.length === 0 ? (
        <p className="empty-state">No metrics defined in loaded SNMP profile.</p>
      ) : (
        <div className="wire-log-scroll">
          <table className="wire-log-table">
            <thead>
              <tr>
                <th>Metric</th>
                <th>OID</th>
                <th>Value</th>
                <th>Edit</th>
              </tr>
            </thead>
            <tbody>
              {metrics.map((m) => {
                const key = `${m.id}:${m.index}`;
                const draft = drafts[key] ?? String(m.value ?? '');
                return (
                  <tr key={key}>
                    <td>
                      <strong>{m.name}</strong>
                      <div className="panel-subtitle mono">{m.id}{m.index > 0 ? `[${m.index}]` : ''}</div>
                    </td>
                    <td className="mono">{m.oid}</td>
                    <td className="mono">
                      {String(m.value ?? '')}{m.unit ? ` ${m.unit}` : ''}
                    </td>
                    <td>
                      <div className="sim-inline-edit">
                        <input
                          aria-label={`Value for ${m.id}`}
                          value={draft}
                          disabled={!canOperate}
                          onChange={(e) => setDrafts((prev) => ({ ...prev, [key]: e.target.value }))}
                        />
                        <button
                          type="button"
                          className="btn btn-secondary btn-sm"
                          disabled={!canOperate}
                          onClick={() =>
                            void onAction({
                              action: 'set_metric',
                              metricId: m.id,
                              index: m.index,
                              value: draft,
                            })
                          }
                        >
                          Set
                        </button>
                      </div>
                    </td>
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
