interface HyperDeckSlotState {
  slotId: number;
  status: string;
  volumeName?: string | null;
  recordingTimeSeconds: number;
  videoFormat?: string | null;
}

interface HyperDeckFrontPanelProps {
  state: Record<string, unknown>;
  canOperate: boolean;
  onAction: (payload: Record<string, unknown>) => Promise<void>;
}

function formatDuration(seconds: number): string {
  const h = Math.floor(seconds / 3600);
  const m = Math.floor((seconds % 3600) / 60);
  const s = seconds % 60;
  return `${String(h).padStart(2, '0')}:${String(m).padStart(2, '0')}:${String(s).padStart(2, '0')}`;
}

export function HyperDeckFrontPanel({ state, canOperate, onAction }: HyperDeckFrontPanelProps) {
  const modelName = String(state.modelName ?? 'HyperDeck Studio');
  const videoFormat = String(state.videoFormat ?? '1080p50');
  const status = String(state.status ?? 'Stopped');
  const timecode = String(state.timecode ?? '00:00:00:00');
  const activeSlotId = Number(state.activeSlotId ?? 1);
  const slots = Array.isArray(state.slots) ? (state.slots as HyperDeckSlotState[]) : [];

  return (
    <section className="panel sim-bench-card" aria-label="HyperDeck front panel">
      <div className="panel-header">
        <div>
          <h3>{modelName}</h3>
          <p className="panel-subtitle">
            {videoFormat} · Active Slot {activeSlotId}
          </p>
        </div>
        <span className={`badge ${status === 'Recording' ? 'badge-critical' : status === 'Playing' ? 'badge-connected' : 'badge-secondary'}`}>
          {status}
        </span>
      </div>

      <div className="hyperdeck-oled">
        <div className="hyperdeck-oled-status">{status.toUpperCase()}</div>
        <div className="hyperdeck-oled-tc mono">{timecode}</div>
      </div>

      <div className="sim-action-row">
        <button
          type="button"
          className="btn btn-primary btn-sm"
          disabled={!canOperate}
          onClick={() => void onAction({ action: 'play' })}
        >
          Play
        </button>
        <button
          type="button"
          className="btn btn-secondary btn-sm"
          disabled={!canOperate}
          onClick={() => void onAction({ action: 'stop' })}
        >
          Stop
        </button>
        <button
          type="button"
          className="btn btn-danger btn-sm"
          disabled={!canOperate}
          onClick={() => void onAction({ action: 'record' })}
        >
          Record
        </button>
      </div>

      <div className="hyperdeck-slots-grid">
        {slots.map((slot) => {
          const mounted = slot.status.toLowerCase() === 'mounted';
          return (
            <div key={slot.slotId} className={`hyperdeck-slot-card ${slot.slotId === activeSlotId ? 'active' : ''}`}>
              <div className="device-item-top">
                <strong>Slot {slot.slotId}</strong>
                <span className={`badge ${mounted ? 'badge-connected' : 'badge-disconnected'}`}>
                  {slot.status}
                </span>
              </div>
              <div className="mono">{slot.volumeName || '—'}</div>
              <div className="panel-subtitle mono">
                Remaining: {formatDuration(slot.recordingTimeSeconds)}
              </div>
              <div className="config-actions">
                <button
                  type="button"
                  className="btn btn-secondary btn-sm"
                  disabled={!canOperate}
                  onClick={() => void onAction({ action: 'toggle_slot_media', slotId: slot.slotId })}
                >
                  {mounted ? 'Eject' : 'Insert'}
                </button>
                <button
                  type="button"
                  className="btn btn-secondary btn-sm"
                  disabled={!canOperate}
                  onClick={() => void onAction({ action: 'set_disk_full', slotId: slot.slotId, remainingSeconds: 0 })}
                >
                  Disk Full
                </button>
              </div>
            </div>
          );
        })}
      </div>
    </section>
  );
}
