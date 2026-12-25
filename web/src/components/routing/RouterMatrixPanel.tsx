import { memo, useCallback, useEffect, useMemo, useState, type MouseEvent } from 'react';
import { usePortTelemetryHover, type PortHoverAnchor, type PortHoverTarget } from '../../hooks/usePortTelemetryHover';
import type { Crosspoint, DeviceSummary, ResolvedPortLabel, RouterPort } from '../../types/broadcast';
import { PortSignalTooltip } from '../topology/PortSignalTooltip';

interface RouterMatrixPanelProps {
  device: DeviceSummary;
  ports: RouterPort[];
  crosspoints: Crosspoint[];
  resolvedPortLabels?: ResolvedPortLabel[];
  topologyId?: string;
  telemetryCacheVersion?: number;
  error: string | null;
  isAdmin?: boolean;
  onRoute: (destinationIndex: number, sourceIndex: number, level: string) => Promise<void>;
  onToggleLock?: (destinationIndex: number, isLocked: boolean, level: string) => Promise<void>;
  onForceUnlock?: (destinationIndex: number, level: string) => Promise<void>;
}

type MatrixViewMode = 'xy' | 'table';
type LabelDisplayMode = 'mnemonic' | 'traced' | 'number';

interface HoveredCell {
  outIndex: number;
  inIndex: number;
}

function formatPortMnemonic(port: RouterPort): string {
  return port.label.trim() || String(port.index + 1);
}

function makeResolvedKey(direction: 'Input' | 'Output', level: string, index: number): string {
  return `${direction}|${level.toLowerCase()}|${index}`;
}

interface XyMatrixGridProps {
  deviceId: string;
  labelMode: LabelDisplayMode;
  selectedLevel: string;
  filteredInputs: RouterPort[];
  filteredOutputs: RouterPort[];
  crosspointByDest: Map<number, Crosspoint>;
  resolvedByKey: Map<string, ResolvedPortLabel>;
  canLock: boolean;
  isAdmin: boolean;
  hasForceUnlock: boolean;
  lockingDest: number | null;
  routingCell: string | null;
  onTake: (destIndex: number, sourceIndex: number) => void;
  onToggleLock: (destIndex: number, nextLocked: boolean) => void;
  onForceUnlock: (destIndex: number) => void;
  onHoverCell: (cell: HoveredCell | null) => void;
  onHeaderHoverStart?: (target: PortHoverTarget, anchor: PortHoverAnchor) => void;
  onHeaderHoverEnd?: () => void;
}

const XyMatrixGrid = memo(function XyMatrixGrid({
  deviceId,
  labelMode,
  selectedLevel,
  filteredInputs,
  filteredOutputs,
  crosspointByDest,
  resolvedByKey,
  canLock,
  isAdmin,
  hasForceUnlock,
  lockingDest,
  routingCell,
  onTake,
  onToggleLock,
  onForceUnlock,
  onHoverCell,
  onHeaderHoverStart,
  onHeaderHoverEnd,
}: XyMatrixGridProps) {
  const handleMouseOver = useCallback(
    (e: MouseEvent<HTMLTableSectionElement>) => {
      const target = e.target as HTMLElement | null;
      const btn = target?.closest<HTMLButtonElement>('button[data-out-idx][data-in-idx]');
      if (!btn) return;
      const outIndex = Number(btn.dataset.outIdx);
      const inIndex = Number(btn.dataset.inIdx);
      if (Number.isInteger(outIndex) && Number.isInteger(inIndex)) {
        onHoverCell({ outIndex, inIndex });
      }
    },
    [onHoverCell],
  );

  const handleMouseLeave = useCallback(() => {
    onHoverCell(null);
  }, [onHoverCell]);

  const isNumberMode = labelMode === 'number';

  return (
    <div className="xy-matrix-wrap">
      <table
        className={`xy-table ${isNumberMode ? 'xy-table-numbers' : 'xy-table-mnemonic'}`}
        aria-label="XY router crosspoint matrix"
      >
        <thead>
          <tr>
            <th className="xy-corner" title="Outputs (rows) / Inputs (columns)">
              O/I
            </th>
            {filteredInputs.map((input) => {
              const resolved = resolvedByKey.get(
                makeResolvedKey('Input', input.level || selectedLevel, input.index),
              );
              const tracedLabel = resolved
                ? (resolved.isLostOrImpacted || !resolved.tracedSourceLabel
                    ? 'Sin señal'
                    : resolved.tracedSourceLabel)
                : 'Sin señal';
              const colDisplay = labelMode === 'traced' ? tracedLabel : formatPortMnemonic(input);
              const titleText = `IN ${input.index + 1}: ${input.label} · ${
                resolved?.tracedSourceLabel && !resolved.isLostOrImpacted
                  ? `← ${resolved.tracedSourceLabel}`
                  : 'Sin señal'
              }`;

              return (
                <th
                  key={input.index}
                  className="xy-col-header"
                  title={titleText}
                  onMouseEnter={
                    onHeaderHoverStart
                      ? (e) =>
                          onHeaderHoverStart(
                            {
                              nodeId: deviceId,
                              portIndex: input.index,
                              direction: 'in',
                              level: input.level || selectedLevel,
                            },
                            { x: e.clientX, y: e.clientY },
                          )
                      : undefined
                  }
                  onMouseLeave={onHeaderHoverEnd}
                >
                  {isNumberMode ? (
                    <span className="xy-port-index mono">{input.index + 1}</span>
                  ) : (
                    <span className="xy-port-label">{colDisplay}</span>
                  )}
                </th>
              );
            })}
          </tr>
        </thead>
        <tbody onMouseOver={handleMouseOver} onMouseLeave={handleMouseLeave}>
          {filteredOutputs.map((output) => {
            const xpt = crosspointByDest.get(output.index);
            const isLocked = xpt?.isLocked ?? output.isLocked ?? false;
            const ownership =
              xpt?.lockOwnership ?? output.lockOwnership ?? (isLocked ? 'LockedByOther' : 'Unlocked');
            const activeSource = xpt?.sourceIndex;
            const lockTag = ownership === 'Owned' ? 'O' : ownership === 'LockedByOther' ? 'L' : 'U';
            const lockTooltip =
              ownership === 'Owned'
                ? `Unlock your lock on ${output.label} (O)`
                : ownership === 'LockedByOther'
                  ? 'Locked by another client (L)'
                  : `Lock ${output.label}`;

            const resolvedOut = resolvedByKey.get(
              makeResolvedKey('Output', output.level || selectedLevel, output.index),
            );
            const tracedOutLabel = resolvedOut
              ? (resolvedOut.isLostOrImpacted || !resolvedOut.tracedSourceLabel
                  ? 'Sin señal'
                  : resolvedOut.tracedSourceLabel)
              : 'Sin señal';
            const rowDisplay = labelMode === 'traced' ? tracedOutLabel : formatPortMnemonic(output);

            return (
              <tr key={output.index} className={isLocked ? 'xy-row-locked' : undefined}>
                <th
                  scope="row"
                  className="xy-row-header"
                  title={`OUT ${output.index + 1}: ${output.label} · ${
                    resolvedOut?.tracedSourceLabel && !resolvedOut.isLostOrImpacted
                      ? `← ${resolvedOut.tracedSourceLabel}`
                      : 'Sin señal'
                  }${isLocked ? ` (Locked: ${ownership})` : ''}`}
                  onMouseEnter={
                    onHeaderHoverStart
                      ? (e) =>
                          onHeaderHoverStart(
                            {
                              nodeId: deviceId,
                              portIndex: output.index,
                              direction: 'out',
                              level: output.level || selectedLevel,
                            },
                            { x: e.clientX, y: e.clientY },
                          )
                      : undefined
                  }
                  onMouseLeave={onHeaderHoverEnd}
                >
                  <div className="xy-row-title">
                    {isNumberMode ? (
                      <span className="xy-port-index mono">{output.index + 1}</span>
                    ) : (
                      <span className="xy-port-label">{rowDisplay}</span>
                    )}
                  </div>
                  {canLock ? (
                    <div className="xy-lock-controls">
                      <button
                        type="button"
                        className={`xy-lock-pill ${
                          ownership === 'Owned'
                            ? 'vh-lock-owned'
                            : isLocked
                              ? 'badge-critical'
                              : 'btn-secondary'
                        }`}
                        disabled={lockingDest === output.index || ownership === 'LockedByOther'}
                        title={lockTooltip}
                        aria-label={lockTooltip}
                        onClick={() => onToggleLock(output.index, !isLocked)}
                      >
                        {lockingDest === output.index ? '…' : lockTag}
                      </button>
                      {isAdmin && ownership === 'LockedByOther' && hasForceUnlock && (
                        <button
                          type="button"
                          className="xy-lock-pill badge-critical"
                          disabled={lockingDest === output.index}
                          title={`Force unlock ${output.label} (F)`}
                          aria-label={`Force unlock ${output.label} (F)`}
                          onClick={() => onForceUnlock(output.index)}
                        >
                          F
                        </button>
                      )}
                    </div>
                  ) : (
                    isLocked && (
                      <span
                        className={`xy-lock-pill ${
                          ownership === 'Owned' ? 'vh-lock-owned' : 'badge-critical'
                        }`}
                        title={ownership === 'Owned' ? 'Owned (O)' : 'Locked (L)'}
                      >
                        {lockTag}
                      </span>
                    )
                  )}
                </th>
                {filteredInputs.map((input) => {
                  const isActive = activeSource === input.index;
                  const cellKey = `${output.index}:${input.index}`;
                  const isRouting = routingCell === cellKey;

                  return (
                    <td key={input.index} className="xy-cell-td">
                      <button
                        type="button"
                        data-out-idx={output.index}
                        data-in-idx={input.index}
                        className={[
                          'xy-cell',
                          isActive ? 'xy-cell-active' : '',
                          isLocked ? 'xy-cell-locked' : '',
                          isRouting ? 'xy-cell-routing' : '',
                        ]
                          .filter(Boolean)
                          .join(' ')}
                        aria-pressed={isActive}
                        aria-label={`Route ${input.label} to ${output.label}`}
                        title={
                          isLocked
                            ? `Output ${output.label} is locked`
                            : isActive
                              ? `Active: ${input.label} → ${output.label}`
                              : `Take ${input.label} → ${output.label}`
                        }
                        disabled={isLocked || routingCell !== null}
                        onClick={() => onTake(output.index, input.index)}
                      >
                        {isRouting ? '…' : isActive ? '●' : ''}
                      </button>
                    </td>
                  );
                })}
              </tr>
            );
          })}
        </tbody>
      </table>
    </div>
  );
});

const LEVEL_ORDER: Record<string, number> = {
  video: 0,
  monitoring: 1,
  serial: 2,
};

export function RouterMatrixPanel({
  device,
  ports,
  crosspoints,
  resolvedPortLabels,
  topologyId,
  telemetryCacheVersion = 0,
  error,
  isAdmin = false,
  onRoute,
  onToggleLock,
  onForceUnlock,
}: RouterMatrixPanelProps) {
  const levels = useMemo(() => {
    const set = new Set<string>();
    for (const xpt of crosspoints) set.add(xpt.level);
    for (const port of ports) {
      if (port.level) set.add(port.level);
    }
    if (set.size === 0) set.add('Video');
    return Array.from(set).sort((a, b) => {
      const oa = LEVEL_ORDER[a.toLowerCase()] ?? 99;
      const ob = LEVEL_ORDER[b.toLowerCase()] ?? 99;
      return oa !== ob ? oa - ob : a.localeCompare(b);
    });
  }, [ports, crosspoints]);

  const [selectedLevel, setSelectedLevel] = useState<string>(levels[0]);
  const [viewMode, setViewMode] = useState<MatrixViewMode>('xy');
  const [labelMode, setLabelMode] = useState<LabelDisplayMode>('mnemonic');
  const [hoveredCell, setHoveredCell] = useState<HoveredCell | null>(null);
  const [inputFilter, setInputFilter] = useState('');
  const [outputFilter, setOutputFilter] = useState('');
  const [pendingSources, setPendingSources] = useState<Record<number, number>>({});
  const [routingCell, setRoutingCell] = useState<string | null>(null);
  const [lockingDest, setLockingDest] = useState<number | null>(null);
  const [routeError, setRouteError] = useState<string | null>(null);
  const canLock = device.capabilities.includes('RouterLockControl') && Boolean(onToggleLock);
  const portHover = usePortTelemetryHover({
    topologyId,
    disabled: viewMode !== 'xy' || !topologyId,
    cacheVersion: telemetryCacheVersion,
  });

  useEffect(() => {
    if (!levels.includes(selectedLevel)) {
      setSelectedLevel(levels[0]);
    }
  }, [levels, selectedLevel]);

  const inputPorts = useMemo(() => {
    const direct = ports
      .filter(
        (p) =>
          p.direction === 'Input' &&
          (!p.level || p.level.toLowerCase() === selectedLevel.toLowerCase()),
      )
      .sort((a, b) => a.index - b.index);
    if (direct.length === 0 && selectedLevel.toLowerCase() === 'monitoring') {
      return ports
        .filter(
          (p) =>
            p.direction === 'Input' &&
            (!p.level || p.level.toLowerCase() === 'video'),
        )
        .sort((a, b) => a.index - b.index);
    }
    return direct;
  }, [ports, selectedLevel]);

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

  const allInputs = useMemo<RouterPort[]>(() => {
    if (inputPorts.length > 0) {
      return inputPorts;
    }
    const maxIndex = levelCrosspoints.reduce(
      (max, xpt) => Math.max(max, xpt.sourceIndex, xpt.destinationIndex),
      outputPorts.length > 0 ? outputPorts.length - 1 : 3,
    );
    return Array.from({ length: maxIndex + 1 }, (_, index) => ({
      index,
      label: `Input ${index + 1}`,
      direction: 'Input' as const,
      level: selectedLevel,
      isLocked: false,
    }));
  }, [inputPorts, levelCrosspoints, outputPorts.length, selectedLevel]);

  const allOutputs = useMemo<RouterPort[]>(() => {
    const byIndex = new Map<number, RouterPort>();
    for (const port of outputPorts) {
      byIndex.set(port.index, port);
    }
    for (const xpt of levelCrosspoints) {
      if (!byIndex.has(xpt.destinationIndex)) {
        byIndex.set(xpt.destinationIndex, {
          index: xpt.destinationIndex,
          label: `Output ${xpt.destinationIndex + 1}`,
          direction: 'Output',
          level: selectedLevel,
          isLocked: xpt.isLocked,
        });
      }
    }
    return Array.from(byIndex.values()).sort((a, b) => a.index - b.index);
  }, [outputPorts, levelCrosspoints, selectedLevel]);

  const normalizedInputFilter = inputFilter.trim().toLowerCase();
  const normalizedOutputFilter = outputFilter.trim().toLowerCase();

  const filteredInputs = useMemo(
    () =>
      normalizedInputFilter
        ? allInputs.filter(
            (port) =>
              port.label.toLowerCase().includes(normalizedInputFilter) ||
              String(port.index + 1).includes(normalizedInputFilter),
          )
        : allInputs,
    [allInputs, normalizedInputFilter],
  );

  const filteredOutputs = useMemo(
    () =>
      normalizedOutputFilter
        ? allOutputs.filter(
            (port) =>
              port.label.toLowerCase().includes(normalizedOutputFilter) ||
              String(port.index + 1).includes(normalizedOutputFilter),
          )
        : allOutputs,
    [allOutputs, normalizedOutputFilter],
  );

  const inputByIndex = useMemo(() => {
    const map = new Map<number, RouterPort>();
    for (const port of allInputs) map.set(port.index, port);
    return map;
  }, [allInputs]);

  const outputByIndex = useMemo(() => {
    const map = new Map<number, RouterPort>();
    for (const port of allOutputs) map.set(port.index, port);
    return map;
  }, [allOutputs]);

  const inputLabelByIndex = useMemo(() => {
    const map = new Map<number, string>();
    for (const port of allInputs) {
      map.set(port.index, `${port.index + 1}: ${port.label}`);
    }
    return map;
  }, [allInputs]);

  const sourceLabel = (index: number): string =>
    inputLabelByIndex.get(index) ?? `Input ${index + 1}`;

  const resolvedByKey = useMemo(() => {
    const map = new Map<string, ResolvedPortLabel>();
    for (const r of resolvedPortLabels ?? []) {
      map.set(makeResolvedKey(r.direction, r.level, r.portIndex), r);
    }
    return map;
  }, [resolvedPortLabels]);

  const hoveredSummary = useMemo(() => {
    if (!hoveredCell) return null;
    const input = inputByIndex.get(hoveredCell.inIndex);
    const output = outputByIndex.get(hoveredCell.outIndex);
    if (!input || !output) return null;
    const xpt = crosspointByDest.get(output.index);
    const isActive = xpt?.sourceIndex === input.index;
    const isLocked = xpt?.isLocked ?? output.isLocked ?? false;
    const resolvedIn = resolvedByKey.get(makeResolvedKey('Input', input.level || selectedLevel, input.index));
    const resolvedOut = resolvedByKey.get(makeResolvedKey('Output', output.level || selectedLevel, output.index));
    const inTag = resolvedIn?.tracedSourceLabel && !resolvedIn.isLostOrImpacted
      ? `${input.label} ← ${resolvedIn.tracedSourceLabel}`
      : resolvedPortLabels
        ? `${input.label} · Sin señal`
        : input.label;
    const outTag = resolvedOut?.tracedSourceLabel && !resolvedOut.isLostOrImpacted
      ? `${output.label} ← ${resolvedOut.tracedSourceLabel}`
      : resolvedPortLabels
        ? `${output.label} · Sin señal`
        : output.label;
    const status = isLocked ? ' [Locked]' : isActive ? ' [Active]' : '';
    return `IN ${input.index + 1} (${inTag}) → OUT ${output.index + 1} (${outTag})${status}`;
  }, [hoveredCell, inputByIndex, outputByIndex, crosspointByDest, resolvedByKey, resolvedPortLabels, selectedLevel]);

  const handleHoverCell = useCallback((cell: HoveredCell | null) => {
    setHoveredCell((prev) => {
      if (prev === null && cell === null) return prev;
      if (prev && cell && prev.outIndex === cell.outIndex && prev.inIndex === cell.inIndex) {
        return prev;
      }
      return cell;
    });
  }, []);

  const executeTake = useCallback(
    async (destIndex: number, sourceIndex: number) => {
      const cellKey = `${destIndex}:${sourceIndex}`;
      setRouteError(null);
      setRoutingCell(cellKey);
      try {
        await onRoute(destIndex, sourceIndex, selectedLevel);
      } catch (err) {
        setRouteError(err instanceof Error ? err.message : String(err));
      } finally {
        setRoutingCell(null);
      }
    },
    [onRoute, selectedLevel],
  );

  const executeToggleLock = useCallback(
    async (destIndex: number, nextLocked: boolean) => {
      if (!onToggleLock) return;
      setRouteError(null);
      setLockingDest(destIndex);
      try {
        await onToggleLock(destIndex, nextLocked, selectedLevel);
      } catch (err) {
        setRouteError(err instanceof Error ? err.message : String(err));
      } finally {
        setLockingDest(null);
      }
    },
    [onToggleLock, selectedLevel],
  );

  const executeForceUnlock = useCallback(
    async (destIndex: number) => {
      if (!onForceUnlock) return;
      setRouteError(null);
      setLockingDest(destIndex);
      try {
        await onForceUnlock(destIndex, selectedLevel);
      } catch (err) {
        setRouteError(err instanceof Error ? err.message : String(err));
      } finally {
        setLockingDest(null);
      }
    },
    [onForceUnlock, selectedLevel],
  );

  const handleTakeSync = useCallback(
    (destIndex: number, sourceIndex: number) => {
      void executeTake(destIndex, sourceIndex);
    },
    [executeTake],
  );

  const handleToggleLockSync = useCallback(
    (destIndex: number, nextLocked: boolean) => {
      void executeToggleLock(destIndex, nextLocked);
    },
    [executeToggleLock],
  );

  const handleForceUnlockSync = useCallback(
    (destIndex: number) => {
      void executeForceUnlock(destIndex);
    },
    [executeForceUnlock],
  );

  const hasFilters = inputFilter.length > 0 || outputFilter.length > 0;

  return (
    <section className="panel">
      <div className="panel-header">
        <div>
          <h2>Router Matrix Control</h2>
          <p className="panel-subtitle">
            {device.name} — IRouterControl ({allInputs.length}×{allOutputs.length})
          </p>
        </div>

        <div className="alarm-controls">
          <div className="level-tabs" role="tablist" aria-label="Matrix view mode">
            <button
              type="button"
              role="tab"
              aria-selected={viewMode === 'xy'}
              className={`btn btn-sm ${viewMode === 'xy' ? 'btn-primary' : 'btn-secondary'}`}
              onClick={() => setViewMode('xy')}
            >
              XY Matrix
            </button>
            <button
              type="button"
              role="tab"
              aria-selected={viewMode === 'table'}
              className={`btn btn-sm ${viewMode === 'table' ? 'btn-primary' : 'btn-secondary'}`}
              onClick={() => setViewMode('table')}
            >
              Table
            </button>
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
      </div>

      {allOutputs.length > 0 && (
        <div className="xy-filters">
          <input
            type="search"
            value={inputFilter}
            onChange={(e) => setInputFilter(e.target.value)}
            placeholder="Filter inputs…"
            aria-label="Filter inputs"
          />
          <input
            type="search"
            value={outputFilter}
            onChange={(e) => setOutputFilter(e.target.value)}
            placeholder="Filter outputs…"
            aria-label="Filter outputs"
          />
          {hasFilters && (
            <button
              type="button"
              className="btn btn-secondary btn-sm"
              onClick={() => {
                setInputFilter('');
                setOutputFilter('');
              }}
            >
              Clear
            </button>
          )}
          {viewMode === 'xy' && (
            <>
              <div className="xy-label-toggle" role="group" aria-label="Port label mode">
                <button
                  type="button"
                  aria-pressed={labelMode === 'mnemonic'}
                  className={`btn btn-sm ${labelMode === 'mnemonic' ? 'btn-primary' : 'btn-secondary'}`}
                  title="Show assigned port mnemonics only"
                  onClick={() => setLabelMode('mnemonic')}
                >
                  Mnemonic
                </button>
                <button
                  type="button"
                  aria-pressed={labelMode === 'traced'}
                  className={`btn btn-sm ${labelMode === 'traced' ? 'btn-primary' : 'btn-secondary'}`}
                  title="Show upstream traced signal names"
                  onClick={() => setLabelMode('traced')}
                >
                  Traced
                </button>
                <button
                  type="button"
                  aria-pressed={labelMode === 'number'}
                  className={`btn btn-sm ${labelMode === 'number' ? 'btn-primary' : 'btn-secondary'}`}
                  title="Show port numbers only"
                  onClick={() => setLabelMode('number')}
                >
                  #
                </button>
              </div>
              <span className="xy-hover-readout mono" aria-live="polite">
                {hoveredSummary ?? 'Hover crosspoint'}
              </span>
            </>
          )}
        </div>
      )}

      {(error || routeError) && <p className="inline-error">{routeError ?? error}</p>}

      {allOutputs.length === 0 ? (
        <p className="empty-state">
          No crosspoints or ports reported yet for level <strong>{selectedLevel}</strong>.
        </p>
      ) : filteredOutputs.length === 0 || filteredInputs.length === 0 ? (
        <p className="empty-state">No inputs or outputs match the active filters.</p>
      ) : viewMode === 'xy' ? (
        <XyMatrixGrid
          deviceId={device.id}
          labelMode={labelMode}
          selectedLevel={selectedLevel}
          filteredInputs={filteredInputs}
          filteredOutputs={filteredOutputs}
          crosspointByDest={crosspointByDest}
          resolvedByKey={resolvedByKey}
          canLock={canLock}
          isAdmin={isAdmin}
          hasForceUnlock={Boolean(onForceUnlock)}
          lockingDest={lockingDest}
          routingCell={routingCell}
          onTake={handleTakeSync}
          onToggleLock={handleToggleLockSync}
          onForceUnlock={handleForceUnlockSync}
          onHoverCell={handleHoverCell}
          onHeaderHoverStart={topologyId ? portHover.onPortHoverStart : undefined}
          onHeaderHoverEnd={topologyId ? portHover.onPortHoverEnd : undefined}
        />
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
              {filteredOutputs.map((output) => {
                const xpt = crosspointByDest.get(output.index);
                const isLocked = xpt?.isLocked ?? output.isLocked ?? false;
                const ownership = xpt?.lockOwnership ?? output.lockOwnership ?? (isLocked ? 'LockedByOther' : 'Unlocked');
                const currentSource = xpt?.sourceIndex ?? 0;
                const targetSource = pendingSources[output.index] ?? currentSource;
                const isRouting = routingCell?.startsWith(`${output.index}:`) ?? false;

                return (
                  <tr key={output.index}>
                    <td>
                      <span className="mono muted">{output.index + 1}:</span> {output.label}
                    </td>
                    <td className="mono">{xpt ? sourceLabel(xpt.sourceIndex) : '—'}</td>
                    <td>
                      {canLock ? (
                        <div className="vh-lock-actions">
                          <button
                            type="button"
                            className={`btn btn-sm lock-toggle-btn ${
                              ownership === 'Owned'
                                ? 'vh-lock-owned'
                                : isLocked
                                  ? 'badge-critical'
                                  : 'btn-secondary'
                            }`}
                            disabled={lockingDest === output.index || ownership === 'LockedByOther'}
                            onClick={() => void executeToggleLock(output.index, !isLocked)}
                          >
                            {lockingDest === output.index
                              ? '…'
                              : ownership === 'Owned'
                                ? 'Owned (O)'
                                : ownership === 'LockedByOther'
                                  ? 'Locked (L)'
                                  : 'Unlocked (U)'}
                          </button>
                          {isAdmin && ownership === 'LockedByOther' && onForceUnlock && (
                            <button
                              type="button"
                              className="btn btn-sm badge-critical"
                              disabled={lockingDest === output.index}
                              onClick={() => void executeForceUnlock(output.index)}
                            >
                              Force (F)
                            </button>
                          )}
                        </div>
                      ) : (
                        <span
                          className={`badge ${
                            ownership === 'Owned'
                              ? 'vh-lock-owned'
                              : isLocked
                                ? 'badge-critical'
                                : 'badge-connected'
                          }`}
                        >
                          {ownership === 'Owned' ? 'Owned (O)' : isLocked ? 'Locked (L)' : 'Unlocked (U)'}
                        </span>
                      )}
                    </td>
                    <td>
                      <select
                        className="inline-select"
                        value={targetSource}
                        onChange={(e) =>
                          setPendingSources((prev) => ({
                            ...prev,
                            [output.index]: Number(e.target.value),
                          }))
                        }
                        disabled={isLocked}
                      >
                        {allInputs.map((src) => (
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
                        disabled={isLocked || isRouting}
                        onClick={() => void executeTake(output.index, targetSource)}
                      >
                        {isRouting ? 'Taking…' : 'Take'}
                      </button>
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      )}

      <PortSignalTooltip
        open={portHover.open}
        loading={portHover.loading}
        error={portHover.error}
        anchor={portHover.anchor}
        snapshot={portHover.snapshot}
        onMouseEnter={portHover.onTooltipMouseEnter}
        onMouseLeave={portHover.onTooltipMouseLeave}
      />
    </section>
  );
}
