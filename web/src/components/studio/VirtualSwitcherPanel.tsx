import { useEffect, useMemo, useState } from 'react';
import type { DeviceSummary, SwitcherState } from '../../types/broadcast';

interface VirtualSwitcherPanelProps {
  devices: DeviceSummary[];
  switcherByDevice: Record<string, SwitcherState>;
  canOperate: boolean;
  canAdmin: boolean;
  onSelectPreview: (deviceId: string, sourceIndex: number) => Promise<void>;
  onSelectProgram: (deviceId: string, sourceIndex: number) => Promise<void>;
  onCut: (deviceId: string) => Promise<void>;
  onCreateDemoSwitcher: () => Promise<void>;
}

export function VirtualSwitcherPanel({
  devices,
  switcherByDevice,
  canOperate,
  canAdmin,
  onSelectPreview,
  onSelectProgram,
  onCut,
  onCreateDemoSwitcher,
}: VirtualSwitcherPanelProps) {
  const switchers = useMemo(
    () => devices.filter((d) => d.capabilities.includes('SwitcherControl')),
    [devices],
  );
  const [selectedId, setSelectedId] = useState<string>('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (switchers.length > 0 && !switchers.some((s) => s.id === selectedId)) {
      setSelectedId(switchers[0].id);
    }
  }, [switchers, selectedId]);

  const activeDevice = switchers.find((s) => s.id === selectedId) ?? null;
  const state = activeDevice ? switcherByDevice[activeDevice.id] ?? null : null;

  const runOp = async (fn: () => Promise<void>) => {
    setBusy(true);
    setError(null);
    try {
      await fn();
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusy(false);
    }
  };

  const pgmLabel =
    state?.sources.find((s) => s.index === state.programSourceIndex)?.label ?? '—';
  const pvwLabel =
    state?.sources.find((s) => s.index === state.previewSourceIndex)?.label ?? '—';

  return (
    <section className="panel hw-panel">
      <div className="panel-header">
        <div>
          <h2>Virtual Vision Mixer (PGM / PVW / CUT)</h2>
          <p className="panel-subtitle">
            Live production bus controller backed by segregated ISwitcherControl and optional TSL
            tally bridge.
          </p>
        </div>

        <div className="alarm-controls">
          {switchers.length > 0 && (
            <select
              aria-label="Selected switcher device"
              value={selectedId}
              onChange={(e) => setSelectedId(e.target.value)}
            >
              {switchers.map((sw) => (
                <option key={sw.id} value={sw.id}>
                  {sw.name}
                </option>
              ))}
            </select>
          )}
          {state && (
            <div className="switcher-readout mono">
              <span className="readout-pgm">PGM: {pgmLabel}</span>
              <span className="readout-pvw">PVW: {pvwLabel}</span>
            </div>
          )}
        </div>
      </div>

      {error && <p className="inline-error">{error}</p>}

      {!activeDevice ? (
        <div className="empty-state">
          <p>No active SwitcherControl vision mixer configured yet.</p>
          {canAdmin && (
            <button
              type="button"
              className="btn btn-primary btn-sm"
              disabled={busy}
              onClick={() => void runOp(onCreateDemoSwitcher)}
            >
              {busy ? 'Creating…' : '+ Create Virtual Vision Mixer'}
            </button>
          )}
        </div>
      ) : !state ? (
        <p className="empty-state">Loading switcher state…</p>
      ) : (
        <div className="switcher-layout">
          <div className="switcher-buses">
            <div className="hw-bank">
              <div className="hw-bank-label hw-label-pgm">PROGRAM (ON AIR)</div>
              <div className="hw-btn-grid">
                {state.sources.map((src) => (
                  <button
                    key={`pgm-${src.index}`}
                    type="button"
                    disabled={!canOperate || busy}
                    className={`hw-btn ${src.index === state.programSourceIndex ? 'hw-btn-pgm' : ''}`}
                    onClick={() => void runOp(() => onSelectProgram(activeDevice.id, src.index))}
                  >
                    <span className="hw-btn-top mono">{src.index}</span>
                    <span className="hw-btn-label">{src.label}</span>
                  </button>
                ))}
              </div>
            </div>

            <div className="hw-bank">
              <div className="hw-bank-label hw-label-pvw">PREVIEW (NEXT)</div>
              <div className="hw-btn-grid">
                {state.sources.map((src) => (
                  <button
                    key={`pvw-${src.index}`}
                    type="button"
                    disabled={!canOperate || busy}
                    className={`hw-btn ${src.index === state.previewSourceIndex ? 'hw-btn-pvw' : ''}`}
                    onClick={() => void runOp(() => onSelectPreview(activeDevice.id, src.index))}
                  >
                    <span className="hw-btn-top mono">{src.index}</span>
                    <span className="hw-btn-label">{src.label}</span>
                  </button>
                ))}
              </div>
            </div>
          </div>

          <div className="switcher-transition-col">
            <button
              type="button"
              className="hw-btn hw-btn-cut"
              disabled={!canOperate || busy}
              onClick={() => void runOp(() => onCut(activeDevice.id))}
            >
              {busy ? '…' : 'CUT'}
            </button>
          </div>
        </div>
      )}
    </section>
  );
}
