import { useState } from 'react';
import { Handle, Position, type NodeProps } from '@xyflow/react';
import { getSignalTypeStyle } from '../../utils/signalPalette';
import { DEV_IN_HANDLE, DEV_OUT_HANDLE, type AnyFlowNode } from './types';

export function OffPageConnectorNode({ data, selected }: NodeProps<AnyFlowNode>) {
  const [editing, setEditing] = useState(false);
  const [draft, setDraft] = useState(data.offPageTargetLabel || data.name);

  const isInput = (data.offPageDirection ?? 'Input') === 'Input';
  const sigStyle = getSignalTypeStyle(data.signalType);
  const canJump = Boolean(data.linkedTopologyId && data.onJumpToTopology);
  const displayLabel = data.offPageTargetLabel || data.name;

  const commitRename = () => {
    const trimmed = draft.trim();
    setEditing(false);
    if (trimmed && trimmed !== displayLabel) {
      data.onRenameNode?.(data.deviceId, trimmed);
    } else {
      setDraft(displayLabel);
    }
  };

  return (
    <div
      className={[
        'bc-offpage',
        isInput ? 'bc-offpage-in' : 'bc-offpage-out',
        data.isTraced ? 'flow-node-traced' : '',
        data.isDimmed ? 'flow-node-dimmed' : '',
        selected ? 'flow-node-selected' : '',
      ]
        .filter(Boolean)
        .join(' ')}
      style={{ borderColor: sigStyle.stroke }}
      title={displayLabel}
      onDoubleClick={(e) => {
        if (canJump && !editing) {
          e.stopPropagation();
          data.onJumpToTopology?.(data.linkedTopologyId!);
        }
      }}
    >
      {!isInput && (
        <Handle
          type="target"
          position={Position.Left}
          id={DEV_IN_HANDLE}
          className="flow-handle flow-handle-port flow-handle-in"
          style={{ backgroundColor: sigStyle.stroke }}
        />
      )}

      <div className="bc-offpage-arrow" style={{ color: sigStyle.stroke }}>
        {isInput ? '▶' : '◀'}
      </div>
      <div className="bc-offpage-body">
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
                setDraft(displayLabel);
                setEditing(false);
              }
            }}
          />
        ) : (
          <div
            className="bc-offpage-title"
            title="Doble clic para renombrar"
            onDoubleClick={(e) => {
              if (!data.onRenameNode) return;
              e.stopPropagation();
              setDraft(displayLabel);
              setEditing(true);
            }}
          >
            {displayLabel}
          </div>
        )}
        <div className="bc-offpage-meta mono">
          <span style={{ color: sigStyle.stroke }}>{sigStyle.label}</span>
          <span>·</span>
          <span>{isInput ? 'SHEET IN' : 'SHEET OUT'}</span>
          {data.offPageSignalName && (
            <>
              <span>·</span>
              <span className="bc-offpage-signal" title={`Señal propagada: ${data.offPageSignalName}`}>
                {data.offPageSignalName}
              </span>
            </>
          )}
        </div>
      </div>

      {isInput && (
        <Handle
          type="source"
          position={Position.Right}
          id={DEV_OUT_HANDLE}
          className="flow-handle flow-handle-port flow-handle-out"
          style={{ backgroundColor: sigStyle.stroke }}
        />
      )}
    </div>
  );
}
