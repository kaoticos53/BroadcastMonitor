import { useState } from 'react';
import type { NodeProps } from '@xyflow/react';
import type { AnyFlowNode } from './types';

export function RoomContainerNode({ data, selected }: NodeProps<AnyFlowNode>) {
  const [editing, setEditing] = useState(false);
  const [draft, setDraft] = useState(data.name);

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
        'bc-room-container',
        data.isDropTarget ? 'bc-room-drop-target' : '',
        selected ? 'flow-node-selected' : '',
      ]
        .filter(Boolean)
        .join(' ')}
      style={{
        width: data.roomWidth ?? 460,
        height: data.roomHeight ?? 320,
      }}
    >
      <div className="bc-room-header">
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
            className="bc-room-title"
            title="Doble clic para renombrar sala"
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
        {data.subtitle && <span className="bc-room-sub mono">{data.subtitle}</span>}
        {data.onFitRoom && (
          <button
            type="button"
            className="bc-room-fit-btn nodrag nopan"
            title="Ajustar tamaño de sala a los equipos interiores"
            onClick={(e) => {
              e.stopPropagation();
              data.onFitRoom?.(data.deviceId);
            }}
          >
            Ajustar
          </button>
        )}
      </div>
    </div>
  );
}
