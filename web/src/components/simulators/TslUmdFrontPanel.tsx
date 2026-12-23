import { useState } from 'react';

interface TslDisplayItem {
  screen: number;
  index: number;
  text: string;
  leftTally: string;
  rightTally: string;
  textTally: string;
}

interface TslUmdFrontPanelProps {
  state: Record<string, unknown>;
  canOperate: boolean;
  onAction: (payload: Record<string, unknown>) => Promise<void>;
}

function tallyClass(value: string): string {
  const normalized = (value || 'Off').toLowerCase();
  if (normalized === 'red') return 'tally-led-red';
  if (normalized === 'green') return 'tally-led-green';
  if (normalized === 'amber') return 'tally-led-amber';
  return 'tally-led-off';
}

export function TslUmdFrontPanel({ state, canOperate, onAction }: TslUmdFrontPanelProps) {
  const version = String(state.version ?? '5.0');
  const transport = String(state.transport ?? 'udp').toUpperCase();
  const brightness = typeof state.brightness === 'number' ? state.brightness : 3;
  const displays = Array.isArray(state.displays) ? (state.displays as TslDisplayItem[]) : [];

  const [testIndex, setTestIndex] = useState(0);
  const [testText, setTestText] = useState('CAM 1 TEST');
  const [testLeft, setTestLeft] = useState('Red');
  const [testRight, setTestRight] = useState('Green');

  const opacity = 0.45 + (Math.min(3, Math.max(0, brightness)) / 3) * 0.55;

  return (
    <section className="panel sim-bench-card" aria-label="TSL UMD front panel">
      <div className="panel-header">
        <div>
          <h3>TSL UMD Rack Displays</h3>
          <p className="panel-subtitle">
            v{version} · {transport} · {displays.length} active display(s)
          </p>
        </div>
        <span className="badge badge-info mono">BRT {brightness}/3</span>
      </div>

      {displays.length === 0 ? (
        <p className="empty-state">
          Waiting for TSL UMD packets… Send a real v{version} {transport} packet or use Send Test UMD below.
        </p>
      ) : (
        <div className="umd-rack-grid">
          {displays.map((d) => (
            <div key={`${d.screen}-${d.index}`} className="umd-rack-unit">
              <div className="umd-rack-addr mono">
                S{d.screen}:#{d.index}
              </div>
              <div className="umd-rack-screen" style={{ opacity }}>
                <span
                  className={`tally-led ${tallyClass(d.leftTally)}`}
                  title={`Left tally: ${d.leftTally}`}
                />
                <span className={`umd-rack-text mono umd-text-${d.textTally.toLowerCase()}`}>
                  {d.text || '—'}
                </span>
                <span
                  className={`tally-led ${tallyClass(d.rightTally)}`}
                  title={`Right tally: ${d.rightTally}`}
                />
              </div>
            </div>
          ))}
        </div>
      )}

      <div className="sim-action-row">
        <label className="sim-mini-field">
          Index
          <input
            type="number"
            min={0}
            max={126}
            value={testIndex}
            disabled={!canOperate}
            onChange={(e) => setTestIndex(Number(e.target.value))}
          />
        </label>
        <label className="sim-mini-field">
          Text
          <input
            value={testText}
            disabled={!canOperate}
            onChange={(e) => setTestText(e.target.value)}
          />
        </label>
        <label className="sim-mini-field">
          Left
          <select value={testLeft} disabled={!canOperate} onChange={(e) => setTestLeft(e.target.value)}>
            <option value="Off">Off</option>
            <option value="Red">Red</option>
            <option value="Green">Green</option>
            <option value="Amber">Amber</option>
          </select>
        </label>
        <label className="sim-mini-field">
          Right
          <select value={testRight} disabled={!canOperate} onChange={(e) => setTestRight(e.target.value)}>
            <option value="Off">Off</option>
            <option value="Red">Red</option>
            <option value="Green">Green</option>
            <option value="Amber">Amber</option>
          </select>
        </label>
        <button
          type="button"
          className="btn btn-primary btn-sm"
          disabled={!canOperate}
          onClick={() =>
            void onAction({
              action: 'send_test_umd',
              screen: 0,
              index: testIndex,
              text: testText,
              leftTally: testLeft,
              rightTally: testRight,
              textTally: 'Off',
            })
          }
        >
          Send Test UMD
        </button>
      </div>
    </section>
  );
}
