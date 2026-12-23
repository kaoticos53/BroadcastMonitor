import { useState } from 'react';

interface VideohubClientInfo {
  id: string;
  remote: string;
}

interface VideohubFrontPanelProps {
  state: Record<string, unknown>;
  canOperate: boolean;
  onAction: (payload: Record<string, unknown>) => Promise<void>;
}

export function VideohubFrontPanel({ state, canOperate, onAction }: VideohubFrontPanelProps) {
  const modelName = String(state.modelName ?? 'Blackmagic Videohub');
  const videoInputs = Number(state.videoInputs ?? 0);
  const videoOutputs = Number(state.videoOutputs ?? 0);
  const takeMode = Boolean(state.takeMode);
  const routing = (state.routing ?? {}) as Record<string, number>;
  const lockedOutputs = Array.isArray(state.lockedOutputs) ? (state.lockedOutputs as number[]) : [];
  const inputStatuses = (state.inputStatuses ?? {}) as Record<string, string>;
  const clients = Array.isArray(state.clients) ? (state.clients as VideohubClientInfo[]) : [];

  const [dest, setDest] = useState(0);
  const [src, setSrc] = useState(0);
  const [sdiInput, setSdiInput] = useState(0);

  const isLocked = lockedOutputs.includes(dest);

  return (
    <section className="panel sim-bench-card" aria-label="Videohub front panel">
      <div className="panel-header">
        <div>
          <h3>{modelName}</h3>
          <p className="panel-subtitle">
            {videoInputs}×{videoOutputs} · Take Mode: {takeMode ? 'ON' : 'OFF'} · {clients.length} client(s)
          </p>
        </div>
        <div className="sim-pill-row">
          {lockedOutputs.length > 0 && <span className="badge badge-warning">LOCKED</span>}
          {clients.map((c) => (
            <span key={c.id} className="badge badge-info mono">
              {c.remote}
            </span>
          ))}
        </div>
      </div>

      <div className="sim-status-strip">
        {Object.entries(routing)
          .slice(0, 12)
          .map(([outIdx, inIdx]) => {
            const outNum = Number(outIdx);
            const locked = lockedOutputs.includes(outNum);
            return (
              <div key={outIdx} className={`sim-xpt-chip mono ${locked ? 'locked' : ''}`}>
                <span>OUT {outNum + 1}</span>
                <strong>← IN {Number(inIdx) + 1}</strong>
                {locked && <span className="sim-lock-dot">L</span>}
              </div>
            );
          })}
      </div>

      {Object.keys(inputStatuses).length > 0 && (
        <div className="sim-pill-row">
          {Object.entries(inputStatuses)
            .slice(0, 12)
            .map(([idx, status]) => (
              <span
                key={idx}
                className={`badge mono ${status.toLowerCase() === 'none' ? 'badge-critical' : 'badge-connected'}`}
              >
                IN {Number(idx) + 1}: {status}
              </span>
            ))}
        </div>
      )}

      <div className="sim-action-row">
        <label className="sim-mini-field">
          OUT (0-based)
          <input
            type="number"
            min={0}
            max={Math.max(0, videoOutputs - 1)}
            value={dest}
            disabled={!canOperate}
            onChange={(e) => setDest(Number(e.target.value))}
          />
        </label>
        <label className="sim-mini-field">
          IN (0-based)
          <input
            type="number"
            min={0}
            max={Math.max(0, videoInputs - 1)}
            value={src}
            disabled={!canOperate}
            onChange={(e) => setSrc(Number(e.target.value))}
          />
        </label>
        <button
          type="button"
          className="btn btn-primary btn-sm"
          disabled={!canOperate}
          onClick={() => void onAction({ action: 'front_panel_take', destination: dest, source: src })}
        >
          Local Take
        </button>
        <button
          type="button"
          className="btn btn-secondary btn-sm"
          disabled={!canOperate}
          onClick={() => void onAction({ action: 'external_lock', destination: dest, locked: !isLocked })}
        >
          {isLocked ? 'Unlock External' : 'Lock as Other'}
        </button>

        <label className="sim-mini-field">
          SDI IN
          <input
            type="number"
            min={0}
            max={Math.max(0, videoInputs - 1)}
            value={sdiInput}
            disabled={!canOperate}
            onChange={(e) => setSdiInput(Number(e.target.value))}
          />
        </label>
        <button
          type="button"
          className="btn btn-secondary btn-sm"
          disabled={!canOperate}
          onClick={() => void onAction({ action: 'toggle_sdi_loss', inputIndex: sdiInput })}
        >
          Toggle SDI LOS
        </button>
      </div>
    </section>
  );
}
