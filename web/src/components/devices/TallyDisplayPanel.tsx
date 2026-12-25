import { useState, type FormEvent } from 'react';
import type {
  DeviceSummary,
  SendUmdRequest,
  TallyState,
  UmdUpdate,
} from '../../types/broadcast';

interface TallyDisplayPanelProps {
  device: DeviceSummary;
  displays: UmdUpdate[];
  error: string | null;
  onSend: (payload: SendUmdRequest) => Promise<void>;
}

const TALLY_STATES: TallyState[] = ['Off', 'Red', 'Green', 'Amber'];

function tallyClass(state: TallyState): string {
  return `tally-pill tally-${state.toLowerCase()}`;
}

export function TallyDisplayPanel({
  device,
  displays,
  error,
  onSend,
}: TallyDisplayPanelProps) {
  const [screen, setScreen] = useState(0);
  const [index, setIndex] = useState(0);
  const [text, setText] = useState('');
  const [leftTally, setLeftTally] = useState<TallyState>('Off');
  const [rightTally, setRightTally] = useState<TallyState>('Off');
  const [textTally, setTextTally] = useState<TallyState>('Off');
  const [sending, setSending] = useState(false);
  const [sendError, setSendError] = useState<string | null>(null);

  const handleLoad = (entry: UmdUpdate) => {
    setScreen(entry.screen);
    setIndex(entry.index);
    setText(entry.text);
    setLeftTally(entry.leftTally);
    setRightTally(entry.rightTally);
    setTextTally(entry.textTally);
    setSendError(null);
  };

  const handleSubmit = async (e: FormEvent) => {
    e.preventDefault();
    setSending(true);
    setSendError(null);
    try {
      await onSend({
        screen: Number(screen),
        index: Number(index),
        text,
        leftTally,
        rightTally,
        textTally,
      });
    } catch (err) {
      setSendError(err instanceof Error ? err.message : String(err));
    } finally {
      setSending(false);
    }
  };

  return (
    <section className="panel">
      <div className="panel-header">
        <div>
          <h2>Tally / UMD Displays</h2>
          <p className="panel-subtitle">
            {device.name} — ITallyDisplay ({displays.length} active)
          </p>
        </div>
      </div>

      {(error || sendError) && <p className="inline-error">{sendError ?? error}</p>}

      <form className="device-form" onSubmit={(e) => void handleSubmit(e)}>
        <div className="tally-form-grid">
          <label>
            Screen
            <input
              type="number"
              min={0}
              max={65535}
              value={screen}
              onChange={(e) => setScreen(Number(e.target.value))}
            />
          </label>
          <label>
            Index
            <input
              type="number"
              min={0}
              max={65535}
              value={index}
              onChange={(e) => setIndex(Number(e.target.value))}
            />
          </label>
          <label className="tally-text-field">
            UMD Text
            <input
              type="text"
              value={text}
              onChange={(e) => setText(e.target.value)}
              placeholder="CAM 1"
            />
          </label>
          <label>
            Left Tally
            <select
              value={leftTally}
              onChange={(e) => setLeftTally(e.target.value as TallyState)}
            >
              {TALLY_STATES.map((state) => (
                <option key={state} value={state}>
                  {state}
                </option>
              ))}
            </select>
          </label>
          <label>
            Right Tally
            <select
              value={rightTally}
              onChange={(e) => setRightTally(e.target.value as TallyState)}
            >
              {TALLY_STATES.map((state) => (
                <option key={state} value={state}>
                  {state}
                </option>
              ))}
            </select>
          </label>
          <label>
            Text Tally
            <select
              value={textTally}
              onChange={(e) => setTextTally(e.target.value as TallyState)}
            >
              {TALLY_STATES.map((state) => (
                <option key={state} value={state}>
                  {state}
                </option>
              ))}
            </select>
          </label>
        </div>

        <div className="config-actions">
          <button type="submit" className="btn btn-primary btn-sm" disabled={sending}>
            {sending ? 'Sending…' : 'Send UMD'}
          </button>
        </div>
      </form>

      {displays.length === 0 ? (
        <p className="empty-state">No UMD updates reported yet for this device.</p>
      ) : (
        <div className="table-wrap">
          <table>
            <thead>
              <tr>
                <th>Screen</th>
                <th>Index</th>
                <th>Text</th>
                <th>Left</th>
                <th>Right</th>
                <th>Text Tally</th>
                <th>Action</th>
              </tr>
            </thead>
            <tbody>
              {displays.map((entry) => (
                <tr key={`${entry.screen}:${entry.index}`}>
                  <td className="mono">{entry.screen}</td>
                  <td className="mono">{entry.index}</td>
                  <td className="mono">{entry.text || '—'}</td>
                  <td>
                    <span className={tallyClass(entry.leftTally)}>{entry.leftTally}</span>
                  </td>
                  <td>
                    <span className={tallyClass(entry.rightTally)}>{entry.rightTally}</span>
                  </td>
                  <td>
                    <span className={tallyClass(entry.textTally)}>{entry.textTally}</span>
                  </td>
                  <td>
                    <button
                      type="button"
                      className="btn btn-secondary btn-sm"
                      onClick={() => handleLoad(entry)}
                    >
                      Load
                    </button>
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
