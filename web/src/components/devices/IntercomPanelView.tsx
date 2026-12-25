import { useCallback, useEffect, useRef, useState } from 'react';
import { apiClient } from '../../services/apiClient';
import type {
  DeviceSummary,
  IntercomKeyState,
  IntercomLedState,
  IntercomPanelState,
} from '../../types/broadcast';

interface IntercomPanelViewProps {
  device: DeviceSummary;
  state: IntercomPanelState | null;
  onStateChange?: (next: IntercomPanelState) => void;
  canOperate?: boolean;
}

const PRTP_SAMPLE_RATE = 8333;

function getLedClass(led: IntercomLedState): string {
  switch (led) {
    case 'GreenFixed':
      return 'intercom-led intercom-led-green';
    case 'RedFixed':
      return 'intercom-led intercom-led-red';
    case 'GreenBlink':
      return 'intercom-led intercom-led-green intercom-led-blink';
    case 'RedBlink':
      return 'intercom-led intercom-led-red intercom-led-blink';
    default:
      return 'intercom-led intercom-led-off';
  }
}

function formatDbfs(dbfs: number | null | undefined): string {
  if (dbfs === null || dbfs === undefined || Number.isNaN(dbfs)) {
    return '-96.0 dBFS';
  }
  return `${dbfs.toFixed(1)} dBFS`;
}

function dbfsToPercent(dbfs: number | null | undefined): number {
  if (dbfs === null || dbfs === undefined || Number.isNaN(dbfs)) {
    return 0;
  }
  // Map -60..0 dBFS to 0..100%
  return Math.max(0, Math.min(100, ((dbfs + 60) / 60) * 100));
}

export function IntercomPanelView({
  device,
  state,
  onStateChange,
  canOperate = true,
}: IntercomPanelViewProps) {
  const [latchMode, setLatchMode] = useState(false);
  const [audioListening, setAudioListening] = useState(false);
  const [audioStatus, setAudioStatus] = useState<'idle' | 'connecting' | 'live' | 'error'>('idle');
  const [error, setError] = useState<string | null>(null);
  const [busyKey, setBusyKey] = useState<number | null>(null);

  const wsRef = useRef<WebSocket | null>(null);
  const audioCtxRef = useRef<AudioContext | null>(null);
  const nextPlayTimeRef = useRef<number>(0);

  const stopAudio = useCallback(() => {
    if (wsRef.current) {
      try {
        wsRef.current.close();
      } catch {
        // ignore close errors
      }
      wsRef.current = null;
    }
    if (audioCtxRef.current) {
      void audioCtxRef.current.close().catch(() => {});
      audioCtxRef.current = null;
    }
    nextPlayTimeRef.current = 0;
    setAudioListening(false);
    setAudioStatus('idle');
  }, []);

  useEffect(() => {
    return () => {
      stopAudio();
    };
  }, [device.id, stopAudio]);

  const toggleAudioMonitor = useCallback(async () => {
    if (audioListening) {
      stopAudio();
      return;
    }

    setError(null);
    setAudioStatus('connecting');

    try {
      const AudioContextCtor =
        window.AudioContext ||
        (window as unknown as { webkitAudioContext: typeof AudioContext }).webkitAudioContext;
      const ctx = new AudioContextCtor();
      if (ctx.state === 'suspended') {
        await ctx.resume();
      }
      audioCtxRef.current = ctx;
      nextPlayTimeRef.current = ctx.currentTime + 0.04;

      const wsUrl = apiClient.getIntercomAudioWsUrl(device.id);
      const ws = new WebSocket(wsUrl);
      ws.binaryType = 'arraybuffer';
      wsRef.current = ws;

      ws.onopen = () => {
        setAudioListening(true);
        setAudioStatus('live');
      };

      ws.onmessage = (evt) => {
        const audioCtx = audioCtxRef.current;
        if (!audioCtx || !(evt.data instanceof ArrayBuffer)) {
          return;
        }

        const pcm16 = new Int16Array(evt.data);
        if (pcm16.length === 0) return;

        const buffer = audioCtx.createBuffer(1, pcm16.length, PRTP_SAMPLE_RATE);
        const channel = buffer.getChannelData(0);
        for (let i = 0; i < pcm16.length; i++) {
          channel[i] = pcm16[i] / 32768;
        }

        const src = audioCtx.createBufferSource();
        src.buffer = buffer;
        src.connect(audioCtx.destination);

        const now = audioCtx.currentTime;
        if (nextPlayTimeRef.current < now) {
          nextPlayTimeRef.current = now + 0.02;
        }
        src.start(nextPlayTimeRef.current);
        nextPlayTimeRef.current += buffer.duration;
      };

      ws.onerror = () => {
        setAudioStatus('error');
        setError('WebSocket audio stream error.');
      };

      ws.onclose = () => {
        setAudioListening(false);
        setAudioStatus((prev) => (prev === 'error' ? 'error' : 'idle'));
      };
    } catch (err) {
      stopAudio();
      setAudioStatus('error');
      setError(err instanceof Error ? err.message : String(err));
    }
  }, [audioListening, device.id, stopAudio]);

  const sendKeyState = useCallback(
    async (keyIndex: number, pressed: boolean) => {
      if (!canOperate) return;
      setBusyKey(keyIndex);
      setError(null);
      try {
        const next = await apiClient.setIntercomKey(device.id, keyIndex, { pressed });
        onStateChange?.(next);
      } catch (err) {
        setError(err instanceof Error ? err.message : String(err));
      } finally {
        setBusyKey(null);
      }
    },
    [canOperate, device.id, onStateChange],
  );

  const handleKeyPress = (key: IntercomKeyState) => {
    if (!canOperate) return;
    if (latchMode) {
      void sendKeyState(key.index, !key.pressed);
    } else {
      void sendKeyState(key.index, true);
    }
  };

  const handleKeyRelease = (key: IntercomKeyState) => {
    if (!canOperate || latchMode || !key.pressed) return;
    void sendKeyState(key.index, false);
  };

  const keys = state?.keys ?? [];
  const rxPercent = dbfsToPercent(state?.rxAudioLevelDbfs);

  return (
    <section className="panel intercom-panel" aria-label="Kroma/AEQ PRTP Virtual Intercom Panel">
      <div className="panel-header intercom-panel-header">
        <div>
          <h2>
            Intercom Panel: {state?.panelName ?? device.name}
          </h2>
          <div className="intercom-panel-subtitle">
            <span>{state?.panelModel ?? 'Kroma/AEQ PRTP'}</span>
            <span>&middot;</span>
            <span>{device.endpoint}</span>
            <span>&middot;</span>
            <span>{state?.keyCount ?? keys.length} Keys</span>
          </div>
        </div>

        <div className="intercom-panel-controls">
          <div className="intercom-meter-wrap" title="PRTP RX K.711 Audio Level">
            <span className="intercom-meter-label">RX {formatDbfs(state?.rxAudioLevelDbfs)}</span>
            <div className="intercom-meter-track">
              <div
                className="intercom-meter-fill"
                style={{ width: `${rxPercent}%` }}
              />
            </div>
          </div>

          <button
            type="button"
            className={`btn btn-small ${latchMode ? 'btn-active' : ''}`}
            onClick={() => setLatchMode((prev) => !prev)}
            title="Toggle between Momentary (PTT) and Latch mode"
          >
            {latchMode ? 'Mode: Latch' : 'Mode: PTT'}
          </button>

          <button
            type="button"
            className={`btn btn-small ${audioListening ? 'btn-primary' : ''}`}
            onClick={() => void toggleAudioMonitor()}
          >
            {audioListening
              ? 'Mute Audio'
              : audioStatus === 'connecting'
                ? 'Connecting Audio...'
                : 'Listen Live (8.33 kHz)'}
          </button>
        </div>
      </div>

      {error && <div className="banner-error">{error}</div>}

      {keys.length === 0 ? (
        <div className="empty-state">Waiting for PRTP panel state...</div>
      ) : (
        <div className="intercom-key-grid">
          {keys.map((key) => {
            const isBusy = busyKey === key.index;
            return (
              <button
                key={key.index}
                type="button"
                disabled={!canOperate || isBusy}
                className={`intercom-key-btn ${key.pressed ? 'is-pressed' : ''}`}
                onPointerDown={() => handleKeyPress(key)}
                onPointerUp={() => handleKeyRelease(key)}
                onPointerLeave={() => handleKeyRelease(key)}
                onKeyDown={(e) => {
                  if (e.key === ' ' || e.key === 'Enter') {
                    e.preventDefault();
                    handleKeyPress(key);
                  }
                }}
                onKeyUp={(e) => {
                  if (e.key === ' ' || e.key === 'Enter') {
                    e.preventDefault();
                    handleKeyRelease(key);
                  }
                }}
                aria-pressed={key.pressed}
              >
                <div className="intercom-key-top">
                  <span className="intercom-key-index">
                    {String(key.index + 1).padStart(2, '0')}
                  </span>
                  <span className={getLedClass(key.ledState)} title={`LED: ${key.ledState}`} />
                </div>
                <div className="intercom-key-label">{key.label}</div>
                <div className="intercom-key-state">
                  {key.pressed ? 'TALK' : key.ledState === 'RedBlink' ? 'CALL' : 'IDLE'}
                </div>
              </button>
            );
          })}
        </div>
      )}
    </section>
  );
}
