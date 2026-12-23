import { useState } from 'react';

interface NmosEmberFrontPanelProps {
  protocol: string;
  state: Record<string, unknown>;
  canOperate: boolean;
  onAction: (payload: Record<string, unknown>) => Promise<void>;
}

export function NmosEmberFrontPanel({ protocol, state, canOperate, onAction }: NmosEmberFrontPanelProps) {
  const [senderLabel, setSenderLabel] = useState('DYN CAM');
  const [paramDrafts, setParamDrafts] = useState<Record<string, string>>({});
  const [swpDest, setSwpDest] = useState(0);
  const [swpSrc, setSwpSrc] = useState(0);

  if (protocol === 'Nmos') {
    const senders = Array.isArray(state.senders) ? (state.senders as Array<{ id: string; label: string; multicastIp?: string }>) : [];
    const receivers = Array.isArray(state.receivers) ? (state.receivers as Array<{ id: string; label: string; routedSenderIndex?: number | null }>) : [];

    return (
      <section className="panel sim-bench-card" aria-label="NMOS front panel">
        <div className="panel-header">
          <div>
            <h3>NMOS ST 2110 Registry</h3>
            <p className="panel-subtitle">
              {senders.length} senders · {receivers.length} receivers
            </p>
          </div>
          <div className="sim-inline-edit">
            <input
              value={senderLabel}
              disabled={!canOperate}
              onChange={(e) => setSenderLabel(e.target.value)}
              placeholder="New sender label"
            />
            <button
              type="button"
              className="btn btn-primary btn-sm"
              disabled={!canOperate}
              onClick={() => void onAction({ action: 'add_sender', label: senderLabel })}
            >
              Add Sender
            </button>
          </div>
        </div>
        <div className="sim-pill-row">
          {senders.map((s) => (
            <div key={s.id} className="sim-trap-chip">
              <span className="mono">{s.label}</span>
              <button
                type="button"
                className="btn btn-secondary btn-sm"
                disabled={!canOperate}
                onClick={() => void onAction({ action: 'remove_sender', senderId: s.id })}
              >
                Remove
              </button>
            </div>
          ))}
        </div>
      </section>
    );
  }

  if (protocol === 'EmberPlus') {
    const parameters = Array.isArray(state.parameters)
      ? (state.parameters as Array<{ path: string; identifier: string; description?: string; value: unknown; unit?: string }>)
      : [];

    return (
      <section className="panel sim-bench-card" aria-label="Ember+ front panel">
        <div className="panel-header">
          <div>
            <h3>Ember+ Glow Tree</h3>
            <p className="panel-subtitle">{parameters.length} parameter(s)</p>
          </div>
        </div>
        <div className="wire-log-scroll">
          <table className="wire-log-table">
            <thead>
              <tr>
                <th>Path</th>
                <th>Identifier</th>
                <th>Value</th>
                <th>Push</th>
              </tr>
            </thead>
            <tbody>
              {parameters.map((p) => {
                const draft = paramDrafts[p.path] ?? String(p.value ?? '');
                return (
                  <tr key={p.path}>
                    <td className="mono">{p.path}</td>
                    <td>{p.description || p.identifier}</td>
                    <td className="mono">
                      {String(p.value ?? '')}{p.unit ? ` ${p.unit}` : ''}
                    </td>
                    <td>
                      <div className="sim-inline-edit">
                        <input
                          value={draft}
                          disabled={!canOperate}
                          onChange={(e) => setParamDrafts((prev) => ({ ...prev, [p.path]: e.target.value }))}
                        />
                        <button
                          type="button"
                          className="btn btn-secondary btn-sm"
                          disabled={!canOperate}
                          onClick={() => void onAction({ action: 'set_parameter', path: p.path, value: draft })}
                        >
                          Push
                        </button>
                      </div>
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      </section>
    );
  }

  // SW-P-08 fallback panel
  const routing = Array.isArray(state.routing)
    ? (state.routing as Array<{ matrix: number; level: number; destination: number; source: number }>)
    : [];

  return (
    <section className="panel sim-bench-card" aria-label="SW-P-08 front panel">
      <div className="panel-header">
        <div>
          <h3>Pro-Bel SW-P-08 Matrix</h3>
          <p className="panel-subtitle">{routing.length} crosspoint(s)</p>
        </div>
      </div>
      <div className="sim-action-row">
        <label className="sim-mini-field">
          OUT (0-based)
          <input type="number" min={0} value={swpDest} disabled={!canOperate} onChange={(e) => setSwpDest(Number(e.target.value))} />
        </label>
        <label className="sim-mini-field">
          IN (0-based)
          <input type="number" min={0} value={swpSrc} disabled={!canOperate} onChange={(e) => setSwpSrc(Number(e.target.value))} />
        </label>
        <button
          type="button"
          className="btn btn-primary btn-sm"
          disabled={!canOperate}
          onClick={() => void onAction({ action: 'front_panel_take', matrix: 0, level: 0, destination: swpDest, source: swpSrc })}
        >
          Local Take
        </button>
      </div>
    </section>
  );
}
