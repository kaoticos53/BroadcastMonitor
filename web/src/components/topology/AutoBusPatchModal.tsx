import { useMemo, useState, type FormEvent } from 'react';
import type {
  DeviceBlueprint,
  SignalType,
  TopologyEdge,
  TopologyNodePosition,
} from '../../types/broadcast';
import {
  getAllowedProtocolsForEdge,
  getCompatibleSignalTypesForPorts,
  validatePortMediaLocal,
} from '../../utils/portMedia';
import { getSignalTypeStyle } from '../../utils/signalPalette';
import type { OutputPortDisplay, InputPortDisplay } from './types';

interface AutoBusPatchModalProps {
  open: boolean;
  nodes: TopologyNodePosition[];
  portsDisplayByDevice: Map<
    string,
    { allInputs: InputPortDisplay[]; allOutputs: OutputPortDisplay[] }
  >;
  blueprintsByDeviceId: Map<string, DeviceBlueprint>;
  onClose: () => void;
  onApplyEdges: (edges: TopologyEdge[]) => void;
}

function incrementWireTag(baseTag: string, offset: number): string {
  const trimmed = baseTag.trim() || '0101-HD';
  const match = trimmed.match(/^(.*?)(\d+)([^0-9]*)$/);
  if (!match) {
    return `${trimmed}-${String(offset + 1).padStart(2, '0')}`;
  }
  const [, prefix, digits, suffix] = match;
  const nextNum = Number(digits) + offset;
  return `${prefix}${String(nextNum).padStart(digits.length, '0')}${suffix}`;
}

export function AutoBusPatchModal({
  open,
  nodes,
  portsDisplayByDevice,
  blueprintsByDeviceId,
  onClose,
  onApplyEdges,
}: AutoBusPatchModalProps) {
  const connectableNodes = useMemo(
    () =>
      nodes.filter(
        (n) =>
          (n.kind ?? 'Device') === 'Device' || n.kind === 'Subsystem',
      ),
    [nodes],
  );

  const [sourceId, setSourceId] = useState<string>(() => connectableNodes[0]?.deviceId ?? '');
  const [targetId, setTargetId] = useState<string>(
    () => connectableNodes[1]?.deviceId ?? connectableNodes[0]?.deviceId ?? '',
  );
  const [startOut, setStartOut] = useState(0);
  const [startIn, setStartIn] = useState(0);
  const [count, setCount] = useState(4);
  const [wirePrefix, setWirePrefix] = useState('0101-HD');
  const [busGroupId, setBusGroupId] = useState('');
  const [signalTypeOverride, setSignalTypeOverride] = useState<SignalType | ''>('');
  const [protocolName, setProtocolName] = useState('');

  const effectiveSourceId = connectableNodes.some((n) => n.deviceId === sourceId)
    ? sourceId
    : connectableNodes[0]?.deviceId ?? '';
  const effectiveTargetId = connectableNodes.some((n) => n.deviceId === targetId)
    ? targetId
    : connectableNodes.find((n) => n.deviceId !== effectiveSourceId)?.deviceId ?? '';

  const srcBp = blueprintsByDeviceId.get(effectiveSourceId) ?? null;
  const dstBp = blueprintsByDeviceId.get(effectiveTargetId) ?? null;
  const srcOutputs = portsDisplayByDevice.get(effectiveSourceId)?.allOutputs ?? [];
  const dstInputs = portsDisplayByDevice.get(effectiveTargetId)?.allInputs ?? [];

  const sampleSrcPortBp =
    srcBp?.ports?.find((p) => p.direction === 'Output' && p.index === startOut) ?? null;
  const sampleDstPortBp =
    dstBp?.ports?.find((p) => p.direction === 'Input' && p.index === startIn) ?? null;

  const compatibleSignals = useMemo(
    () => getCompatibleSignalTypesForPorts(sampleSrcPortBp, sampleDstPortBp),
    [sampleSrcPortBp, sampleDstPortBp],
  );
  const activeSignalType: SignalType =
    signalTypeOverride && compatibleSignals.includes(signalTypeOverride)
      ? signalTypeOverride
      : compatibleSignals[0] ?? 'Sdi';

  const allowedProtocols = useMemo(
    () => getAllowedProtocolsForEdge(srcBp, sampleSrcPortBp, dstBp, sampleDstPortBp),
    [srcBp, sampleSrcPortBp, dstBp, sampleDstPortBp],
  );

  const previewRows = useMemo(() => {
    if (!effectiveSourceId || !effectiveTargetId || effectiveSourceId === effectiveTargetId) {
      return [];
    }
    const safeCount = Math.max(1, Math.min(32, count));
    const rows: {
      outIdx: number;
      inIdx: number;
      outLabel: string;
      inLabel: string;
      wireTag: string;
      compatible: boolean;
      reason?: string;
    }[] = [];

    for (let i = 0; i < safeCount; i++) {
      const outIdx = startOut + i;
      const inIdx = startIn + i;
      const outDisp = srcOutputs.find((p) => p.index === outIdx);
      const inDisp = dstInputs.find((p) => p.index === inIdx);
      const outBp =
        srcBp?.ports?.find((p) => p.direction === 'Output' && p.index === outIdx) ?? null;
      const inBp =
        dstBp?.ports?.find((p) => p.direction === 'Input' && p.index === inIdx) ?? null;

      let compatible = true;
      let reason: string | undefined;
      if (outBp && inBp) {
        const res = validatePortMediaLocal(outBp, inBp);
        compatible = res.isCompatible;
        reason = res.warningMessage ?? undefined;
      }

      rows.push({
        outIdx,
        inIdx,
        outLabel: outDisp?.label ?? outBp?.label ?? `OUT ${outIdx + 1}`,
        inLabel: inDisp?.label ?? inBp?.label ?? `IN ${inIdx + 1}`,
        wireTag: incrementWireTag(wirePrefix, i),
        compatible,
        reason,
      });
    }
    return rows;
  }, [
    effectiveSourceId,
    effectiveTargetId,
    count,
    startOut,
    startIn,
    srcOutputs,
    dstInputs,
    srcBp,
    dstBp,
    wirePrefix,
  ]);

  if (!open) return null;

  const validRows = previewRows.filter((r) => r.compatible);

  const handleSubmit = (e: FormEvent) => {
    e.preventDefault();
    if (validRows.length === 0) return;

    const effectiveBus =
      busGroupId.trim() || `bus-${effectiveSourceId}-${effectiveTargetId}`;
    const stamp = Date.now();
    const newEdges: TopologyEdge[] = validRows.map((row, idx) => ({
      id: `autobus-${effectiveSourceId}-${row.outIdx}-${effectiveTargetId}-${row.inIdx}-${stamp}-${idx}`,
      sourceDeviceId: effectiveSourceId,
      targetDeviceId: effectiveTargetId,
      sourcePortIndex: row.outIdx,
      targetPortIndex: row.inIdx,
      signalType: activeSignalType,
      level:
        activeSignalType === 'Audio' ||
        activeSignalType === 'AudioAnalog' ||
        activeSignalType === 'AudioAes' ||
        activeSignalType === 'AudioDante'
          ? 'Audio'
          : 'Video',
      wireLabel: row.wireTag,
      busGroupId: effectiveBus,
      protocolName: protocolName || null,
    }));

    onApplyEdges(newEdges);
    onClose();
  };

  return (
    <div
      className="modal-backdrop"
      role="dialog"
      aria-modal="true"
      aria-label="Cableado Multi-Puerto Auto-Bus"
    >
      <div className="modal-card autobus-modal">
        <div className="catalog-editor-header">
          <div>
            <h2>Auto-Bus / Patch Multi-Puerto</h2>
            <p className="muted-xs">
              Conecta un lote de puertos consecutivos creando Wire Tags correlativos y un bus ortogonal compartido.
            </p>
          </div>
          <button type="button" className="btn btn-secondary btn-sm" onClick={onClose}>
            Cerrar
          </button>
        </div>

        <form className="autobus-form" onSubmit={handleSubmit}>
          <div className="catalog-meta-grid">
            <label>
              Origen (OUT)
              <select
                value={effectiveSourceId}
                onChange={(e) => setSourceId(e.target.value)}
              >
                {connectableNodes.map((n) => (
                  <option key={n.deviceId} value={n.deviceId}>
                    {n.label || n.deviceId}
                  </option>
                ))}
              </select>
            </label>

            <label>
              Destino (IN)
              <select
                value={effectiveTargetId}
                onChange={(e) => setTargetId(e.target.value)}
              >
                {connectableNodes.map((n) => (
                  <option key={n.deviceId} value={n.deviceId}>
                    {n.label || n.deviceId}
                  </option>
                ))}
              </select>
            </label>

            <label>
              Cantidad de señales
              <div className="autobus-count-row">
                <input
                  type="number"
                  min={1}
                  max={32}
                  value={count}
                  onChange={(e) => setCount(Math.max(1, Math.min(32, Number(e.target.value) || 1)))}
                />
                {[4, 8, 16].map((preset) => (
                  <button
                    key={preset}
                    type="button"
                    className={`btn btn-xs ${count === preset ? 'btn-primary' : 'btn-secondary'}`}
                    onClick={() => setCount(preset)}
                  >
                    {preset}x
                  </button>
                ))}
              </div>
            </label>
          </div>

          <div className="catalog-meta-grid">
            <label>
              Puerto inicial OUT (0-index)
              <input
                type="number"
                min={0}
                value={startOut}
                onChange={(e) => setStartOut(Math.max(0, Number(e.target.value) || 0))}
              />
            </label>

            <label>
              Puerto inicial IN (0-index)
              <input
                type="number"
                min={0}
                value={startIn}
                onChange={(e) => setStartIn(Math.max(0, Number(e.target.value) || 0))}
              />
            </label>

            <label>
              Tipo de señal
              <select
                value={activeSignalType}
                onChange={(e) => setSignalTypeOverride(e.target.value as SignalType)}
              >
                {compatibleSignals.map((sig) => (
                  <option key={sig} value={sig}>
                    {getSignalTypeStyle(sig).label}
                  </option>
                ))}
              </select>
            </label>
          </div>

          <div className="catalog-meta-grid">
            <label>
              Patrón Wire Tag inicial
              <input
                type="text"
                value={wirePrefix}
                placeholder="Ej. 0101-HD o 01-DNT"
                onChange={(e) => setWirePrefix(e.target.value)}
              />
            </label>

            <label>
              Bus Group ID (opcional)
              <input
                type="text"
                value={busGroupId}
                placeholder="Auto si vacío"
                onChange={(e) => setBusGroupId(e.target.value)}
              />
            </label>

            {allowedProtocols.length > 0 && (
              <label>
                Protocolo de control
                <select
                  value={protocolName}
                  onChange={(e) => setProtocolName(e.target.value)}
                >
                  <option value="">Auto ({allowedProtocols[0]})</option>
                  {allowedProtocols.map((p) => (
                    <option key={p} value={p}>
                      {p}
                    </option>
                  ))}
                </select>
              </label>
            )}
          </div>

          <div className="autobus-preview">
            <div className="autobus-preview-head">
              <strong>Previsualización ({validRows.length}/{previewRows.length} válidos)</strong>
            </div>
            <div className="autobus-preview-list">
              {previewRows.map((row) => (
                <div
                  key={`${row.outIdx}-${row.inIdx}`}
                  className={`autobus-preview-row mono ${row.compatible ? '' : 'is-blocked'}`}
                >
                  <span className="autobus-tag">{row.wireTag}</span>
                  <span>
                    {row.outLabel} → {row.inLabel}
                  </span>
                  <span className={row.compatible ? 'autobus-ok' : 'autobus-err'}>
                    {row.compatible ? 'OK' : row.reason || 'Incompatible'}
                  </span>
                </div>
              ))}
            </div>
          </div>

          <div className="catalog-editor-footer">
            <button
              type="submit"
              className="btn btn-primary btn-sm"
              disabled={validRows.length === 0}
            >
              Crear {validRows.length} conexiones en Bus
            </button>
            <button type="button" className="btn btn-secondary btn-sm" onClick={onClose}>
              Cancelar
            </button>
          </div>
        </form>
      </div>
    </div>
  );
}
