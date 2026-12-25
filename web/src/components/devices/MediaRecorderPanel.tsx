import { useState } from 'react';
import { apiClient } from '../../services/apiClient';
import type { AuthStatus, DeviceSummary, MediaRecorderState } from '../../types/broadcast';

interface MediaRecorderPanelProps {
  device: DeviceSummary;
  state: MediaRecorderState | null;
  authStatus: AuthStatus | null;
  onStateChange: (next: MediaRecorderState) => void;
}

function formatRemaining(seconds: number): string {
  const safe = Math.max(0, Math.floor(seconds));
  const h = Math.floor(safe / 3600);
  const m = Math.floor((safe % 3600) / 60);
  const s = safe % 60;
  return `${String(h).padStart(2, '0')}h ${String(m).padStart(2, '0')}m ${String(s).padStart(2, '0')}s`;
}

export function MediaRecorderPanel({
  device,
  state,
  authStatus,
  onStateChange,
}: MediaRecorderPanelProps) {
  const [clipName, setClipName] = useState('');
  const [speed, setSpeed] = useState(100);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const canOperate =
    !authStatus?.authEnabled ||
    authStatus.role === 'Operator' ||
    authStatus.role === 'Admin';

  const runAction = async (fn: () => Promise<MediaRecorderState>) => {
    setBusy(true);
    setError(null);
    try {
      const next = await fn();
      onStateChange(next);
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusy(false);
    }
  };

  const status = state?.status ?? 'Unknown';
  const statusBadgeClass =
    status === 'Recording'
      ? 'rec-badge-rec'
      : status === 'Playing'
        ? 'rec-badge-play'
        : status === 'Preview' || status === 'Shuttle'
          ? 'rec-badge-warn'
          : 'rec-badge-stop';

  return (
    <section className="panel recorder-panel">
      <div className="panel-header">
        <div>
          <h2>Media Recorder Control — {device.name}</h2>
          <p className="panel-subtitle">
            {state?.modelName ?? 'Blackmagic HyperDeck'} · {state?.videoFormat ?? 'Format pending'} · TCP 9993
          </p>
        </div>
        <span className={`pill ${statusBadgeClass}`}>{status.toUpperCase()}</span>
      </div>

      {error && <div className="banner-error">{error}</div>}

      <div className="rec-display-row">
        <div className="rec-timecode-box">
          <span className="rec-tc-label">TIMECODE</span>
          <span className="rec-tc-value">{state?.timecode ?? '00:00:00:00'}</span>
          <span className="rec-tc-meta">
            Slot {state?.activeSlotId ?? '—'} · Clip {state?.activeClipId ?? '—'} · Speed {state?.speed ?? 0}%
          </span>
        </div>

        <div className="rec-transport-controls">
          <div className="rec-buttons">
            <button
              type="button"
              className="btn rec-btn-record"
              disabled={!canOperate || busy}
              onClick={() => void runAction(() => apiClient.recorderRecord(device.id, clipName))}
            >
              ● REC
            </button>
            <button
              type="button"
              className="btn rec-btn-play"
              disabled={!canOperate || busy}
              onClick={() => void runAction(() => apiClient.recorderPlay(device.id, speed))}
            >
              ▶ PLAY
            </button>
            <button
              type="button"
              className="btn"
              disabled={!canOperate || busy}
              onClick={() => void runAction(() => apiClient.recorderStop(device.id))}
            >
              ■ STOP
            </button>
          </div>
          <div className="rec-options-row">
            <input
              type="text"
              className="rec-input"
              placeholder="Optional clip name (e.g. News_Take1)"
              value={clipName}
              onChange={(e) => setClipName(e.target.value)}
              disabled={!canOperate || busy}
            />
            <select
              className="rec-select"
              value={speed}
              onChange={(e) => setSpeed(Number(e.target.value))}
              disabled={!canOperate || busy}
              aria-label="Playback speed"
            >
              <option value={100}>100%</option>
              <option value={200}>200%</option>
              <option value={50}>50%</option>
              <option value={-100}>-100%</option>
            </select>
          </div>
        </div>
      </div>

      <div className="rec-slots-grid">
        {(state?.slots ?? []).map((slot) => {
          const isActive = state?.activeSlotId === slot.slotId;
          const isMounted = slot.status.toLowerCase() === 'mounted';
          const barPct = Math.min(100, Math.round((slot.recordingTimeSeconds / 10800) * 100));
          return (
            <button
              key={slot.slotId}
              type="button"
              className={`rec-slot-card ${isActive ? 'rec-slot-active' : ''}`}
              disabled={!canOperate || busy || !isMounted}
              onClick={() => void runAction(() => apiClient.recorderSelectSlot(device.id, slot.slotId))}
            >
              <div className="rec-slot-head">
                <strong>Slot {slot.slotId} {slot.volumeName ? `· ${slot.volumeName}` : ''}</strong>
                <span className={`pill ${isMounted ? 'pill-ok' : 'pill-muted'}`}>
                  {isActive ? 'ACTIVE' : slot.status.toUpperCase()}
                </span>
              </div>
              <div className="rec-slot-bar-track">
                <div className="rec-slot-bar-fill" style={{ width: `${barPct}%` }} />
              </div>
              <span className="rec-slot-meta">
                Remaining: {formatRemaining(slot.recordingTimeSeconds)} · {slot.videoFormat ?? '—'}
              </span>
            </button>
          );
        })}
      </div>

      <div className="rec-clips-section">
        <h3>Clips ({state?.clips.length ?? 0})</h3>
        {!state || state.clips.length === 0 ? (
          <p className="panel-subtitle">No clips loaded on active media.</p>
        ) : (
          <table className="data-table">
            <thead>
              <tr>
                <th>ID</th>
                <th>Clip Name</th>
                <th>Start TC</th>
                <th>Duration</th>
                <th>Action</th>
              </tr>
            </thead>
            <tbody>
              {state.clips.map((clip) => {
                const isActive = state.activeClipId === clip.clipId;
                return (
                  <tr key={clip.clipId} className={isActive ? 'rec-clip-active' : undefined}>
                    <td>{clip.clipId}</td>
                    <td className="mono">{clip.name}</td>
                    <td className="mono">{clip.startTimecode}</td>
                    <td className="mono">{clip.duration}</td>
                    <td>
                      <button
                        type="button"
                        className="btn btn-sm"
                        disabled={!canOperate || busy}
                        onClick={() => void runAction(() => apiClient.recorderSelectClip(device.id, clip.clipId))}
                      >
                        {isActive ? 'Cued' : 'Cue'}
                      </button>
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        )}
      </div>
    </section>
  );
}
