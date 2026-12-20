import { useEffect, useMemo, useState } from 'react';
import type { Crosspoint, DeviceSummary, RouterPort } from '../types/broadcast';

interface RouterMatrixPanelProps {
  device: DeviceSummary;
  ports: RouterPort[];
  crosspoints: Crosspoint[];
  error: string | null;
  onRoute: (destinationIndex: number, sourceIndex: number, level: string) => Promise<void>;
}

export function RouterMatrixPanel({
  device,
  ports,
  crosspoints,
  error,
  onRoute,
}: RouterMatrixPanelProps) {
  const levels = useMemo(() => {
    const set = new Set<string>();
    for (const xpt of crosspoints) set.add(xpt.level);
    for (const port of ports) {
      if (port.level) set.add(port.level);
    }
    if (set.size === 0) set.add('Video');
    return Array.from(set);
  }, [ports, crosspoints]);

  const [selectedLevel, setSelectedLevel] = useState<string>(levels[0]);
  const [pendingSources, setPendingSources] = useState<Record<number, number>>({});
  const [routingDest, setRoutingDest] = useState<number | null>(null);
  const [routeError, setRouteError] = useState<string | null>(null);

  useEffect(() => {
    if (!levels.includes(selectedLevel)) {
      setSelectedLevel(levels[0]);
    }
  }, [levels, selectedLevel]);

  const inputPorts = useMemo(
    () =>
      ports
        .filter((p) => p.direction === 'Input')
        .sort((a, b) => a.index - b.index),
    [ports],
  );

  const outputPorts = useMemo(
    () =>
      ports
        .filter(
          (p) =>
            p.direction === 'Output' &&
            (!p.level || p.level.toLowerCase() === selectedLevel.toLowerCase()),
        )
        .sort((a, b) => a.index - b.index),
    [ports, selectedLevel],
  );

  const levelCrosspoints = useMemo(
    () =>
      crosspoints
        .filter((c) => c.level.toLowerCase() === selectedLevel.toLowerCase())
        .sort((a, b) => a.destinationIndex - b.destinationIndex),
    [crosspoints, selectedLevel],
  );

  const crosspointByDest = useMemo(() => {
    const map = new Map<number, Crosspoint>();
    for (const xpt of levelCrosspoints) {
      map.set(xpt.destinationIndex, xpt);
    }
    return map;
  }, [levelCrosspoints]);

  const destinationIndices = useMemo(() => {
    const set = new Set<number>();
    for (const p of outputPorts) set.add(p.index);
    for (const c of levelCrosspoints) set.add(c.destinationIndex);
    return Array.from(set).sort((a, b) => a - b);
  }, [outputPorts, levelCrosspoints]);

  const sourceLabel = (index: number): string => {
    const port = inputPorts.find((p) => p.index === index);
    return port ? `${index + 1}: ${port.label}` : `Input ${index + 1}`;
  };

  const destLabel = (index: number): string => {
    const port = outputPorts.find((p) => p.index === index);
    return port ? `${index + 1}: ${port.label}` : `Output ${index + 1}`;
  };

  const handleTake = async (destIndex: number, fallbackSource: number) => {
    const sourceIndex = pendingSources[destIndex] ?? fallbackSource;
    setRouteError(null);
    setRoutingDest(destIndex);
    try {
      await onRoute(destIndex, sourceIndex, selectedLevel);
    } catch (err) {
      setRouteError(err instanceof Error ? err.message : String(err));
    } finally {
      setRoutingDest(null);
    }
  };

  return (
    <section className="panel">
      <div className="panel-header">
        <div>
          <h2>Router Matrix Control</h2>
          <p className="panel-subtitle">{device.name} — IRouterControl</p>
        </div>
        <div className="level-tabs" role="tablist" aria-label="Router levels">
          {levels.map((level) => (
            <button
              key={level}
              type="button"
              role="tab"
              aria-selected={level === selectedLevel}
              className={`btn btn-sm ${level === selectedLevel ? 'btn-primary' : 'btn-secondary'}`}
              onClick={() => setSelectedLevel(level)}
            >
              {level}
            </button>
          ))}
        </div>
      </div>

      {(error || routeError) && <p className="inline-error">{routeError ?? error}</p>}

      {destinationIndices.length === 0 ? (
        <p className="empty-state">
          No crosspoints or ports reported yet for level <strong>{selectedLevel}</strong>.
        </p>
      ) : (
        <div className="table-wrap">
          <table>
            <thead>
              <tr>
                <th>Destination</th>
                <th>Current Source</th>
                <th>Lock</th>
                <th>Route To</th>
                <th>Action</th>
              </tr>
            </thead>
            <tbody>
              {destinationIndices.map((destIndex) => {
                const xpt = crosspointByDest.get(destIndex);
                const port = outputPorts.find((p) => p.index === destIndex);
                const isLocked = xpt?.isLocked ?? port?.isLocked ?? false;
                const currentSource = xpt?.sourceIndex ?? 0;
                const targetSource = pendingSources[destIndex] ?? currentSource;

                const sourceOptions =
                  inputPorts.length > 0
                    ? inputPorts
                    : Array.from(
                        { length: Math.max(4, currentSource + 1, destinationIndices.length) },
                        (_, idx) => ({
                          index: idx,
                          label: `Input ${idx + 1}`,
                          direction: 'Input' as const,
                          isLocked: false,
                        }),
                      );

                return (
                  <tr key={destIndex}>
                    <td>{destLabel(destIndex)}</td>
                    <td className="mono">{xpt ? sourceLabel(xpt.sourceIndex) : '—'}</td>
                    <td>
                      <span className={`badge ${isLocked ? 'badge-critical' : 'badge-connected'}`}>
                        {isLocked ? 'Locked' : 'Unlocked'}
                      </span>
                    </td>
                    <td>
                      <select
                        className="inline-select"
                        value={targetSource}
                        onChange={(e) =>
                          setPendingSources((prev) => ({
                            ...prev,
                            [destIndex]: Number(e.target.value),
                          }))
                        }
                        disabled={isLocked}
                      >
                        {sourceOptions.map((src) => (
                          <option key={src.index} value={src.index}>
                            {src.index + 1}: {src.label}
                          </option>
                        ))}
                      </select>
                    </td>
                    <td>
                      <button
                        type="button"
                        className="btn btn-primary btn-sm"
                        disabled={isLocked || routingDest === destIndex}
                        onClick={() => void handleTake(destIndex, currentSource)}
                      >
                        {routingDest === destIndex ? 'Taking…' : 'Take'}
                      </button>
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
