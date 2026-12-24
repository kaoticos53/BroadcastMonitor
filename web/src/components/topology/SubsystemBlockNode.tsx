import { useState } from 'react';
import { Handle, Position, type NodeProps } from '@xyflow/react';
import { getSignalTypeStyle } from '../../utils/signalPalette';
import {
  DEV_IN_HANDLE,
  DEV_OUT_HANDLE,
  boundaryInHandleId,
  boundaryOutHandleId,
  type AnyFlowNode,
} from './types';

export function SubsystemBlockNode({ data, selected }: NodeProps<AnyFlowNode>) {
  const [editing, setEditing] = useState(false);
  const [draft, setDraft] = useState(data.name);

  const boundaryPorts = data.boundaryPorts ?? [];
  const inPorts = boundaryPorts.filter((p) => p.direction === 'Input');
  const outPorts = boundaryPorts.filter((p) => p.direction === 'Output');
  const rowCount = Math.max(inPorts.length, outPorts.length);
  const canDrill = Boolean(data.childTopologyId && data.onDrillDown);
  const canCreateAndOpen = Boolean(!data.childTopologyId && data.onCreateAndOpenSubdiagram);

  const commitRename = () => {
    const trimmed = draft.trim();
    setEditing(false);
    if (trimmed && trimmed !== data.name) {
      data.onRenameNode?.(data.deviceId, trimmed);
    } else {
      setDraft(data.name);
    }
  };

  return (
    <div
      className={[
        'flow-node',
        'bc-subsystem-block',
        canDrill || canCreateAndOpen ? 'bc-subsystem-navigable' : '',
        data.isDropTarget ? 'bc-subsystem-drop-target' : '',
        data.isTraced ? 'flow-node-traced' : '',
        data.isDimmed ? 'flow-node-dimmed' : '',
        selected ? 'flow-node-selected' : '',
      ]
        .filter(Boolean)
        .join(' ')}
    >
      {data.isDropTarget && (
        <div className="bc-drop-hint mono">Soltar para mover dentro</div>
      )}

      <div className="bc-subsystem-header">
        <Handle
          type="target"
          position={Position.Left}
          id={DEV_IN_HANDLE}
          className="flow-handle flow-handle-device"
          title="Soltar cable aquí para crear puerto IN dinámico"
        />
        <div className="bc-subsystem-title-wrap">
          <span className="bc-subsystem-tag mono">MACRO</span>
          {editing ? (
            <input
              type="text"
              className="bc-inline-rename nodrag nopan"
              value={draft}
              autoFocus
              onChange={(e) => setDraft(e.target.value)}
              onBlur={commitRename}
              onKeyDown={(e) => {
                if (e.key === 'Enter') commitRename();
                if (e.key === 'Escape') {
                  setDraft(data.name);
                  setEditing(false);
                }
              }}
            />
          ) : (
            <span
              className="bc-subsystem-title"
              title="Doble clic para renombrar"
              onDoubleClick={(e) => {
                if (!data.onRenameNode) return;
                e.stopPropagation();
                setDraft(data.name);
                setEditing(true);
              }}
            >
              {data.name}
            </span>
          )}
        </div>
        {canDrill ? (
          <button
            type="button"
            className="bc-drill-btn nodrag nopan"
            title={`Entrar en subdiagrama: ${data.childTopologyId}`}
            onClick={(e) => {
              e.stopPropagation();
              data.onDrillDown?.(data.childTopologyId!, data.deviceId);
            }}
          >
            ⊞ Abrir
          </button>
        ) : canCreateAndOpen ? (
          <button
            type="button"
            className="bc-drill-btn nodrag nopan"
            title="Crear y abrir subdiagrama interno"
            onClick={(e) => {
              e.stopPropagation();
              data.onCreateAndOpenSubdiagram?.(data.deviceId, data.name);
            }}
          >
            + Abrir
          </button>
        ) : null}
        <Handle
          type="source"
          position={Position.Right}
          id={DEV_OUT_HANDLE}
          className="flow-handle flow-handle-device"
          title="Arrastrar cable desde aquí para crear puerto OUT dinámico"
        />
      </div>

      {data.subtitle && <div className="bc-subsystem-sub muted">{data.subtitle}</div>}

      {rowCount > 0 && (
        <div className="bc-subsystem-pins">
          {Array.from({ length: rowCount }, (_, idx) => {
            const inPin = inPorts[idx];
            const outPin = outPorts[idx];
            const inColor = inPin ? getSignalTypeStyle(inPin.signalType).stroke : undefined;
            const outColor = outPin ? getSignalTypeStyle(outPin.signalType).stroke : undefined;

            return (
              <div key={idx} className="flow-port-row">
                <div className={`flow-port-cell flow-port-cell-in ${inPin ? '' : 'flow-port-empty'}`}>
                  {inPin && (
                    <>
                      <Handle
                        type="target"
                        position={Position.Left}
                        id={boundaryInHandleId(inPin.id)}
                        className="flow-handle flow-handle-port flow-handle-in"
                        style={{ backgroundColor: inColor }}
                      />
                      <span className="bc-pin-dot" style={{ backgroundColor: inColor }} />
                      <span className="flow-port-label">{inPin.label}</span>
                    </>
                  )}
                </div>
                <div className={`flow-port-cell flow-port-cell-out ${outPin ? '' : 'flow-port-empty'}`}>
                  {outPin && (
                    <>
                      <span className="flow-port-label">{outPin.label}</span>
                      <span className="bc-pin-dot" style={{ backgroundColor: outColor }} />
                      <Handle
                        type="source"
                        position={Position.Right}
                        id={boundaryOutHandleId(outPin.id)}
                        className="flow-handle flow-handle-port flow-handle-out"
                        style={{ backgroundColor: outColor }}
                      />
                    </>
                  )}
                </div>
              </div>
            );
          })}
        </div>
      )}

      {data.onAddBoundaryPin && (
        <div className="bc-subsystem-pin-actions">
          <button
            type="button"
            className="bc-pin-add-btn nodrag nopan mono"
            title="Añadir puerto de entrada dinámico (+ Off-Page IN en subdiagrama)"
            onClick={(e) => {
              e.stopPropagation();
              data.onAddBoundaryPin?.(data.deviceId, 'Input');
            }}
          >
            + IN
          </button>
          <button
            type="button"
            className="bc-pin-add-btn nodrag nopan mono"
            title="Añadir puerto de salida dinámico (+ Off-Page OUT en subdiagrama)"
            onClick={(e) => {
              e.stopPropagation();
              data.onAddBoundaryPin?.(data.deviceId, 'Output');
            }}
          >
            + OUT
          </button>
        </div>
      )}

      <div className="bc-subsystem-footer mono">
        <span>{inPorts.length} IN / {outPorts.length} OUT</span>
        <span>{data.childTopologyId ? `→ ${data.childTopologyId}` : 'Sin subdiagrama'}</span>
      </div>
    </div>
  );
}
