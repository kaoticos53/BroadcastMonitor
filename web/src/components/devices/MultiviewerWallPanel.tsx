import { useEffect, useMemo, useState } from 'react';
import type {
  Crosspoint,
  DeviceSummary,
  ResolvedPortLabel,
  RouterPort,
  SendUmdRequest,
  SignalEssence,
  SwitcherState,
  TallyState,
  UmdUpdate,
} from '../../types/broadcast';

interface MultiviewerWallPanelProps {
  devices: DeviceSummary[];
  talliesByDevice: Record<string, UmdUpdate[]>;
  portsByDevice: Record<string, RouterPort[]>;
  crosspointsByDevice: Record<string, Crosspoint[]>;
  switcherByDevice: Record<string, SwitcherState>;
  signalEssencesByDevice?: Record<string, SignalEssence[]>;
  resolvedPortLabelsByDevice?: Record<string, ResolvedPortLabel[]>;
  canOperate: boolean;
  onSendTally: (deviceId: string, payload: SendUmdRequest) => Promise<void>;
}

interface WallTile {
  index: number;
  screen: number;
  title: string;
  subtitle: string;
  leftTally: TallyState;
  rightTally: TallyState;
  isTallyBacked: boolean;
  signalChip?: string;
  isLos?: boolean;
}

const NEXT_TALLY: Record<TallyState, TallyState> = {
  Off: 'Green',
  Green: 'Red',
  Red: 'Amber',
  Amber: 'Off',
};

export function MultiviewerWallPanel({
  devices,
  talliesByDevice,
  portsByDevice,
  crosspointsByDevice,
  switcherByDevice,
  signalEssencesByDevice,
  resolvedPortLabelsByDevice,
  canOperate,
  onSendTally,
}: MultiviewerWallPanelProps) {
  const tallyDevices = useMemo(
    () => devices.filter((d) => d.capabilities.includes('TallyDisplay')),
    [devices],
  );
  const routerDevices = useMemo(
    () => devices.filter((d) => d.capabilities.includes('RouterControl')),
    [devices],
  );
  const switcherDevices = useMemo(
    () => devices.filter((d) => d.capabilities.includes('SwitcherControl')),
    [devices],
  );

  const [gridMode, setGridMode] = useState<'4x2' | '4x4'>('4x2');
  const [selectedTallyId, setSelectedTallyId] = useState<string>('');
  const [busyIdx, setBusyIdx] = useState<number | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (tallyDevices.length > 0 && !tallyDevices.some((d) => d.id === selectedTallyId)) {
      setSelectedTallyId(tallyDevices[0].id);
    }
  }, [tallyDevices, selectedTallyId]);

  const tileCount = gridMode === '4x2' ? 8 : 16;

  const allEssences = useMemo(
    () => Object.values(signalEssencesByDevice ?? {}).flat(),
    [signalEssencesByDevice],
  );

  const tiles: WallTile[] = useMemo(() => {
    const matchEssence = (title: string, idx: number) =>
      allEssences.find((e) => e.signalName.toLowerCase() === title.toLowerCase()) ??
      allEssences[idx];

    if (selectedTallyId && tallyDevices.some((d) => d.id === selectedTallyId)) {
      const updates = talliesByDevice[selectedTallyId] ?? [];
      const byIdx = new Map(updates.map((u) => [u.index, u]));
      const resolvedByIdx = new Map(
        (resolvedPortLabelsByDevice?.[selectedTallyId] ?? [])
          .filter((r) => r.direction === 'Input' && r.level.toLowerCase() === 'video')
          .map((r) => [r.portIndex, r]),
      );
      return Array.from({ length: tileCount }, (_, idx) => {
        const umd = byIdx.get(idx);
        const resolved = resolvedByIdx.get(idx);
        const title = resolved?.effectiveLabel || umd?.text || `WIN ${idx + 1}`;
        const ess = matchEssence(title, idx);
        const isLos = Boolean(resolved?.isLostOrImpacted || ess?.presence === 'LossOfSignal');
        return {
          index: idx,
          screen: umd?.screen ?? 0,
          title,
          subtitle: umd ? `SCR ${umd.screen} · TSL ${idx}` : `TSL ${idx} (No UMD yet)`,
          leftTally: umd?.leftTally ?? 'Off',
          rightTally: umd?.rightTally ?? 'Off',
          isTallyBacked: true,
          signalChip: isLos
            ? 'NO SIGNAL'
            : ess
              ? `${ess.videoFormat} · ${ess.presence === 'Present' ? 'LIVE' : ess.presence.toUpperCase()}`
              : undefined,
          isLos,
        };
      });
    }

    // Fallback: synthesize live wall from active Switcher or Router outputs.
    const swDevice = switcherDevices[0];
    const swState = swDevice ? switcherByDevice[swDevice.id] : undefined;
    if (swState && swState.sources.length > 0) {
      return Array.from({ length: tileCount }, (_, idx) => {
        const src = swState.sources[idx];
        const isPgm = src?.index === swState.programSourceIndex;
        const isPvw = src?.index === swState.previewSourceIndex;
        const tally: TallyState = isPgm ? 'Red' : isPvw ? 'Green' : 'Off';
        return {
          index: idx,
          screen: 0,
          title: src ? src.label : `SPARE ${idx + 1}`,
          subtitle: isPgm ? 'PGM · ON AIR' : isPvw ? 'PVW · NEXT' : src ? 'MIXER IN' : 'UNASSIGNED',
          leftTally: tally,
          rightTally: tally,
          isTallyBacked: false,
        };
      });
    }

    const rDevice = routerDevices[0];
    const rPorts = rDevice ? portsByDevice[rDevice.id] ?? [] : [];
    const rResolvedOut = new Map(
      (rDevice ? resolvedPortLabelsByDevice?.[rDevice.id] ?? [] : [])
        .filter((r) => r.direction === 'Output' && r.level.toLowerCase() === 'video')
        .map((r) => [r.portIndex, r]),
    );
    const inputs = rPorts.filter((p) => p.direction === 'Input');
    const outputs = rPorts
      .filter((p) => p.direction === 'Output')
      .sort((a, b) => a.index - b.index);
    const xpts = rDevice ? crosspointsByDevice[rDevice.id] ?? [] : [];
    const inputByIdx = new Map(inputs.map((i) => [i.index, i.label]));
    const xptByDest = new Map(xpts.map((c) => [c.destinationIndex, c]));

    return Array.from({ length: tileCount }, (_, idx) => {
      const out = outputs[idx];
      const resolved = out ? rResolvedOut.get(out.index) : undefined;
      const xpt = out ? xptByDest.get(out.index) : undefined;
      const srcLabel =
        resolved?.tracedSourceLabel ??
        (xpt ? inputByIdx.get(xpt.sourceIndex) ?? `IN ${xpt.sourceIndex}` : '—');
      const isPgm = (resolved?.effectiveLabel ?? out?.label ?? '').toUpperCase().includes('PGM');
      const isPvw = (resolved?.effectiveLabel ?? out?.label ?? '').toUpperCase().includes('PVW');
      const tally: TallyState = out?.isLocked
        ? 'Amber'
        : isPgm
          ? 'Red'
          : isPvw
            ? 'Green'
            : 'Off';
      return {
        index: idx,
        screen: 0,
        title: resolved?.effectiveLabel ?? (out ? out.label : `PIP ${idx + 1}`),
        subtitle: out ? `SRC: ${srcLabel}${out.isLocked ? ' 🔒' : ''}` : 'NO FEED',
        leftTally: tally,
        rightTally: tally,
        isTallyBacked: false,
        isLos: resolved?.isLostOrImpacted,
      };
    });
  }, [
    allEssences,
    resolvedPortLabelsByDevice,
    selectedTallyId,
    tallyDevices,
    talliesByDevice,
    tileCount,
    switcherDevices,
    switcherByDevice,
    routerDevices,
    portsByDevice,
    crosspointsByDevice,
  ]);

  const handleCycleTally = async (tile: WallTile) => {
    if (!tile.isTallyBacked || !selectedTallyId || !canOperate) return;
    setBusyIdx(tile.index);
    setError(null);
    const nextColor = NEXT_TALLY[tile.leftTally];
    try {
      await onSendTally(selectedTallyId, {
        index: tile.index,
        screen: tile.screen,
        text: tile.title,
        leftTally: nextColor,
        rightTally: nextColor,
        textTally: 'Off',
      });
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusyIdx(null);
    }
  };

  return (
    <section className="panel hw-panel">
      <div className="panel-header">
        <div>
          <h2>Multiviewer &amp; UMD Wall</h2>
          <p className="panel-subtitle">
            {selectedTallyId
              ? 'Live Under-Monitor Displays driven by TSL UMD v3.1/v5.0. Click a window to cycle test tally.'
              : 'No TallyDisplay active — previewing live Mixer/Router feeds.'}
          </p>
        </div>

        <div className="alarm-controls">
          {tallyDevices.length > 0 && (
            <select
              aria-label="Selected TallyDisplay device"
              value={selectedTallyId}
              onChange={(e) => setSelectedTallyId(e.target.value)}
            >
              {tallyDevices.map((d) => (
                <option key={d.id} value={d.id}>
                  {d.name} ({d.protocol})
                </option>
              ))}
            </select>
          )}
          <button
            type="button"
            className={`btn btn-sm ${gridMode === '4x2' ? 'btn-primary' : 'btn-secondary'}`}
            onClick={() => setGridMode('4x2')}
          >
            4×2
          </button>
          <button
            type="button"
            className={`btn btn-sm ${gridMode === '4x4' ? 'btn-primary' : 'btn-secondary'}`}
            onClick={() => setGridMode('4x4')}
          >
            4×4
          </button>
        </div>
      </div>

      {error && <p className="inline-error">{error}</p>}

      <div className={`mv-wall-grid mv-wall-grid-${gridMode}`}>
        {tiles.map((tile) => {
          const tallyClass =
            tile.leftTally === 'Red'
              ? 'mv-tally-red'
              : tile.leftTally === 'Green'
                ? 'mv-tally-green'
                : tile.leftTally === 'Amber'
                  ? 'mv-tally-amber'
                  : 'mv-tally-off';

          return (
            <button
              key={tile.index}
              type="button"
              disabled={!tile.isTallyBacked || !canOperate || busyIdx === tile.index}
              className={`mv-tile ${tallyClass}`}
              onClick={() => void handleCycleTally(tile)}
            >
              <div className="mv-video-area">
                <span className="mv-bars-strip" aria-hidden="true" />
                <span className={`mv-lamp mv-lamp-${tile.leftTally.toLowerCase()}`} />
                <span className="mv-status-tag mono">
                  {tile.isLos
                    ? 'NO SIGNAL'
                    : tile.signalChip
                      ? tile.signalChip
                      : tile.leftTally === 'Red'
                        ? 'ON AIR'
                        : tile.leftTally === 'Green'
                          ? 'PVW'
                          : tile.leftTally === 'Amber'
                            ? 'ISO'
                            : 'IDLE'}
                </span>
                <span className={`mv-lamp mv-lamp-${tile.rightTally.toLowerCase()}`} />
              </div>
              <div className="mv-umd-strip">
                <span className="mv-umd-title">{tile.title}</span>
                <span className="mv-umd-sub mono">{tile.subtitle}</span>
              </div>
            </button>
          );
        })}
      </div>
    </section>
  );
}
