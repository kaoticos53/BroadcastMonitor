import { useEffect, useMemo, useState } from 'react';
import type {
  Crosspoint,
  DeviceSummary,
  RouterPort,
  RoutingSalvo,
  SalvoExecutionResult,
} from '../../types/broadcast';

interface VirtualButtonPanelProps {
  devices: DeviceSummary[];
  portsByDevice: Record<string, RouterPort[]>;
  crosspointsByDevice: Record<string, Crosspoint[]>;
  salvos: RoutingSalvo[];
  canOperate: boolean;
  onRoute: (
    deviceId: string,
    destinationIndex: number,
    sourceIndex: number,
    level: string,
  ) => Promise<void>;
  onToggleLock: (
    deviceId: string,
    destinationIndex: number,
    isLocked: boolean,
    level: string,
  ) => Promise<void>;
  onExecuteSalvo: (salvoId: string) => Promise<SalvoExecutionResult>;
}

export function VirtualButtonPanel({
  devices,
  portsByDevice,
  crosspointsByDevice,
  salvos,
  canOperate,
  onRoute,
  onToggleLock,
  onExecuteSalvo,
}: VirtualButtonPanelProps) {
  const routers = useMemo(
    () => devices.filter((d) => d.capabilities.includes('RouterControl')),
    [devices],
  );
  const [selectedRouterId, setSelectedRouterId] = useState<string>('');
  const [selectedDestIndex, setSelectedDestIndex] = useState<number>(0);
  const [armedSourceIndex, setArmedSourceIndex] = useState<number | null>(null);
  const [busy, setBusy] = useState(false);
  const [statusMessage, setStatusMessage] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (routers.length > 0 && !routers.some((r) => r.id === selectedRouterId)) {
      setSelectedRouterId(routers[0].id);
    }
  }, [routers, selectedRouterId]);

  const activeRouter = routers.find((r) => r.id === selectedRouterId) ?? null;
  const canLock = activeRouter?.capabilities.includes('RouterLockControl') ?? false;

  const inputs = useMemo(
    () =>
      (activeRouter ? portsByDevice[activeRouter.id] ?? [] : [])
        .filter((p) => p.direction === 'Input')
        .sort((a, b) => a.index - b.index),
    [activeRouter, portsByDevice],
  );

  const outputs = useMemo(
    () =>
      (activeRouter ? portsByDevice[activeRouter.id] ?? [] : [])
        .filter((p) => p.direction === 'Output')
        .sort((a, b) => a.index - b.index),
    [activeRouter, portsByDevice],
  );

  const crosspointByDest = useMemo(() => {
    const map = new Map<number, Crosspoint>();
    for (const cp of activeRouter ? crosspointsByDevice[activeRouter.id] ?? [] : []) {
      if (!map.has(cp.destinationIndex) || cp.level.toLowerCase() === 'video') {
        map.set(cp.destinationIndex, cp);
      }
    }
    return map;
  }, [activeRouter, crosspointsByDevice]);

  useEffect(() => {
    if (outputs.length > 0 && !outputs.some((o) => o.index === selectedDestIndex)) {
      setSelectedDestIndex(outputs[0].index);
      setArmedSourceIndex(null);
    }
  }, [outputs, selectedDestIndex]);

  const activeCrosspoint = crosspointByDest.get(selectedDestIndex) ?? null;
  const activeLevel = activeCrosspoint?.level ?? 'Video';
  const inputLabelMap = useMemo(
    () => new Map(inputs.map((i) => [i.index, i.label])),
    [inputs],
  );

  const handleTake = async () => {
    if (!activeRouter || armedSourceIndex === null || !canOperate) return;
    setBusy(true);
    setError(null);
    setStatusMessage(null);
    try {
      await onRoute(activeRouter.id, selectedDestIndex, armedSourceIndex, activeLevel);
      setStatusMessage(
        `TAKE: Out ${selectedDestIndex} ← In ${armedSourceIndex} (${inputLabelMap.get(armedSourceIndex) ?? armedSourceIndex})`,
      );
      setArmedSourceIndex(null);
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusy(false);
    }
  };

  const handleLockToggle = async () => {
    if (!activeRouter || !canLock || !activeCrosspoint || !canOperate) return;
    setBusy(true);
    setError(null);
    setStatusMessage(null);
    try {
      const nextLock = !activeCrosspoint.isLocked;
      await onToggleLock(activeRouter.id, selectedDestIndex, nextLock, activeLevel);
      setStatusMessage(`Out ${selectedDestIndex} ${nextLock ? 'LOCKED' : 'UNLOCKED'}`);
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusy(false);
    }
  };

  const handleSalvo = async (salvo: RoutingSalvo) => {
    if (!canOperate) return;
    setBusy(true);
    setError(null);
    setStatusMessage(null);
    try {
      const res = await onExecuteSalvo(salvo.id);
      setStatusMessage(
        `SALVO "${salvo.name}": ${res.succeededCount} OK, ${res.failedCount} failed`,
      );
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusy(false);
    }
  };

  return (
    <section className="panel hw-panel">
      <div className="panel-header">
        <div>
          <h2>XY Push-Button Control Panel</h2>
          <p className="panel-subtitle">
            Hardware-style illuminated panel operating active routers over their real protocol.
          </p>
        </div>
        {routers.length > 0 && (
          <select
            aria-label="Selected router for virtual button panel"
            value={selectedRouterId}
            onChange={(e) => {
              setSelectedRouterId(e.target.value);
              setArmedSourceIndex(null);
            }}
          >
            {routers.map((r) => (
              <option key={r.id} value={r.id}>
                {r.name} ({r.protocol})
              </option>
            ))}
          </select>
        )}
      </div>

      {!activeRouter ? (
        <p className="empty-state">No active RouterControl devices available.</p>
      ) : (
        <>
          <div className="hw-bank">
            <div className="hw-bank-label">Destinations (Outputs)</div>
            <div className="hw-btn-grid">
              {outputs.map((out) => {
                const xpt = crosspointByDest.get(out.index);
                const isSelected = out.index === selectedDestIndex;
                const isLocked = out.isLocked || xpt?.isLocked === true;
                const routedLabel =
                  xpt !== undefined
                    ? inputLabelMap.get(xpt.sourceIndex) ?? `IN ${xpt.sourceIndex}`
                    : '—';
                return (
                  <button
                    key={out.index}
                    type="button"
                    className={[
                      'hw-btn',
                      isSelected ? 'hw-btn-dest-active' : '',
                      isLocked ? 'hw-btn-locked' : '',
                    ]
                      .filter(Boolean)
                      .join(' ')}
                    onClick={() => {
                      setSelectedDestIndex(out.index);
                      setArmedSourceIndex(null);
                    }}
                  >
                    <span className="hw-btn-top">
                      <span className="mono">{out.index}</span>
                      {isLocked && <span>🔒</span>}
                    </span>
                    <span className="hw-btn-label">{out.label}</span>
                    <span className="hw-btn-sub mono">{routedLabel}</span>
                  </button>
                );
              })}
            </div>
          </div>

          <div className="hw-bank">
            <div className="hw-bank-label">Sources (Inputs)</div>
            <div className="hw-btn-grid">
              {inputs.map((inp) => {
                const isLive = activeCrosspoint?.sourceIndex === inp.index;
                const isArmed = armedSourceIndex === inp.index;
                return (
                  <button
                    key={inp.index}
                    type="button"
                    disabled={!canOperate || activeCrosspoint?.isLocked === true}
                    className={[
                      'hw-btn',
                      isLive ? 'hw-btn-pvw' : '',
                      isArmed ? 'hw-btn-armed' : '',
                    ]
                      .filter(Boolean)
                      .join(' ')}
                    onClick={() => setArmedSourceIndex(inp.index)}
                  >
                    <span className="hw-btn-top mono">{inp.index}</span>
                    <span className="hw-btn-label">{inp.label}</span>
                    <span className="hw-btn-sub">{isLive ? 'ON DEST' : isArmed ? 'ARMED' : ''}</span>
                  </button>
                );
              })}
            </div>
          </div>

          <div className="hw-action-bar">
            <button
              type="button"
              className="hw-btn hw-btn-take"
              disabled={
                !canOperate ||
                busy ||
                armedSourceIndex === null ||
                activeCrosspoint?.isLocked === true
              }
              onClick={() => void handleTake()}
            >
              {busy ? 'WAIT…' : 'TAKE'}
            </button>

            {canLock && (
              <button
                type="button"
                className={`hw-btn ${activeCrosspoint?.isLocked ? 'hw-btn-pgm' : 'hw-btn-util'}`}
                disabled={!canOperate || busy || !activeCrosspoint}
                onClick={() => void handleLockToggle()}
              >
                {activeCrosspoint?.isLocked ? 'UNLOCK' : 'LOCK'}
              </button>
            )}

            <button
              type="button"
              className="hw-btn hw-btn-util"
              disabled={armedSourceIndex === null}
              onClick={() => setArmedSourceIndex(null)}
            >
              CLEAR
            </button>

            {salvos.length > 0 && (
              <div className="hw-salvo-strip">
                {salvos.slice(0, 6).map((salvo) => (
                  <button
                    key={salvo.id}
                    type="button"
                    className="hw-btn hw-btn-salvo"
                    disabled={!canOperate || busy}
                    onClick={() => void handleSalvo(salvo)}
                    title={salvo.description ?? salvo.name}
                  >
                    SALVO: {salvo.name}
                  </button>
                ))}
              </div>
            )}
          </div>

          {statusMessage && <p className="inspector-ok">{statusMessage}</p>}
          {error && <p className="inline-error">{error}</p>}
        </>
      )}
    </section>
  );
}
