import { useMemo, useState, type DragEvent } from 'react';
import type {
  DeviceSummary,
  TopologyNodeKind,
  TopologySummary,
  TopologyViewLevel,
} from '../../types/broadcast';
import { buildSheetTree, type SheetTreeNode } from '../../utils/topologyHierarchy';

export const BROADCAST_DRAG_MIME = 'application/x-broadcast-cad';

export type CadDragPayload =
  | { source: 'primitive'; kind: TopologyNodeKind; direction?: 'Input' | 'Output'; label: string }
  | { source: 'device'; deviceId: string };

interface TopologyWorkbenchSidebarProps {
  topologies: TopologySummary[];
  activeTopologyId: string;
  devices: DeviceSummary[];
  placedDeviceIds: Set<string>;
  canEdit: boolean;
  onNavigateSheet: (topologyId: string) => void;
  onCreateSheet: (name: string, viewLevel: TopologyViewLevel, parentId: string | null) => Promise<void>;
  onRenameSheet?: (topologyId: string, newName: string) => Promise<void>;
  onDeleteSheet?: (topologyId: string, name: string) => Promise<void>;
  onQuickAddPrimitive: (payload: Extract<CadDragPayload, { source: 'primitive' }>) => void;
  onQuickPlaceDevice: (deviceId: string) => void;
}

const PRIMITIVES: {
  label: string;
  shortDesc: string;
  icon: string;
  payload: Extract<CadDragPayload, { source: 'primitive' }>;
}[] = [
  {
    label: 'Bloque Subsistema',
    shortDesc: 'Macro con subdiagrama',
    icon: '⊞',
    payload: { source: 'primitive', kind: 'Subsystem', label: 'NUEVO BLOQUE' },
  },
  {
    label: 'Puerto IN',
    shortDesc: 'Entrada frontera (Sheet IN)',
    icon: '▶',
    payload: { source: 'primitive', kind: 'OffPageConnector', direction: 'Input', label: 'PORT IN' },
  },
  {
    label: 'Puerto OUT',
    shortDesc: 'Salida frontera (Sheet OUT)',
    icon: '◀',
    payload: { source: 'primitive', kind: 'OffPageConnector', direction: 'Output', label: 'PORT OUT' },
  },
  {
    label: 'Sala / Zona',
    shortDesc: 'Contenedor físico',
    icon: '▢',
    payload: { source: 'primitive', kind: 'Group', label: 'SALA' },
  },
  {
    label: 'Fuente Virtual',
    shortDesc: 'Origen sin driver',
    icon: '●',
    payload: { source: 'primitive', kind: 'VirtualSource', label: 'CAM' },
  },
  {
    label: 'Destino Virtual',
    shortDesc: 'Salida / monitor externo',
    icon: '◎',
    payload: { source: 'primitive', kind: 'VirtualDestination', label: 'TX' },
  },
];

function writeDragPayload(e: DragEvent<HTMLElement>, payload: CadDragPayload) {
  e.dataTransfer.setData(BROADCAST_DRAG_MIME, JSON.stringify(payload));
  e.dataTransfer.effectAllowed = 'copyMove';
}

export function TopologyWorkbenchSidebar({
  topologies,
  activeTopologyId,
  devices,
  placedDeviceIds,
  canEdit,
  onNavigateSheet,
  onCreateSheet,
  onRenameSheet,
  onDeleteSheet,
  onQuickAddPrimitive,
  onQuickPlaceDevice,
}: TopologyWorkbenchSidebarProps) {
  const [tab, setTab] = useState<'library' | 'sheets'>('library');
  const [search, setSearch] = useState('');
  const [deviceFilter, setDeviceFilter] = useState<'unplaced' | 'all'>('all');
  const [showNewSheet, setShowNewSheet] = useState(false);
  const [newSheetName, setNewSheetName] = useState('');
  const [newSheetLevel, setNewSheetLevel] = useState<TopologyViewLevel>('Macro');
  const [newSheetAsChild, setNewSheetAsChild] = useState(false);
  const [creatingSheet, setCreatingSheet] = useState(false);
  const [editingSheetId, setEditingSheetId] = useState<string | null>(null);
  const [editingSheetName, setEditingSheetName] = useState('');
  const [renamingSheet, setRenamingSheet] = useState(false);

  const sheetTree = useMemo(() => buildSheetTree(topologies), [topologies]);

  const filteredDevices = useMemo(() => {
    const q = search.trim().toLowerCase();
    return devices
      .filter((d) => (deviceFilter === 'unplaced' ? !placedDeviceIds.has(d.id) : true))
      .filter((d) => {
        if (!q) return true;
        return (
          d.name.toLowerCase().includes(q) ||
          d.id.toLowerCase().includes(q) ||
          d.protocol.toLowerCase().includes(q)
        );
      })
      .sort((a, b) => a.name.localeCompare(b.name));
  }, [devices, placedDeviceIds, deviceFilter, search]);

  const handleSubmitNewSheet = async (e: React.FormEvent) => {
    e.preventDefault();
    const trimmed = newSheetName.trim();
    if (!trimmed) return;
    setCreatingSheet(true);
    try {
      await onCreateSheet(trimmed, newSheetLevel, newSheetAsChild ? activeTopologyId : null);
      setNewSheetName('');
      setShowNewSheet(false);
    } finally {
      setCreatingSheet(false);
    }
  };

  const handleCommitRename = async (e: React.FormEvent, topologyId: string) => {
    e.preventDefault();
    const trimmed = editingSheetName.trim();
    if (!trimmed || !onRenameSheet) {
      setEditingSheetId(null);
      return;
    }
    setRenamingSheet(true);
    try {
      await onRenameSheet(topologyId, trimmed);
      setEditingSheetId(null);
    } finally {
      setRenamingSheet(false);
    }
  };

  const renderTreeNode = (node: SheetTreeNode) => {
    const isActive = node.summary.id === activeTopologyId;
    const isMacro = node.summary.viewLevel === 'Macro';
    const isEditing = editingSheetId === node.summary.id;
    const canDelete = canEdit && node.summary.id !== 'default' && Boolean(onDeleteSheet);

    return (
      <div key={node.summary.id}>
        {isEditing ? (
          <form
            className="bc-tree-rename-form"
            style={{ paddingLeft: `${0.5 + node.depth * 0.85}rem` }}
            onSubmit={(e) => void handleCommitRename(e, node.summary.id)}
          >
            <input
              type="text"
              value={editingSheetName}
              autoFocus
              disabled={renamingSheet}
              aria-label={`Renombrar hoja ${node.summary.name}`}
              onChange={(e) => setEditingSheetName(e.target.value)}
              onKeyDown={(e) => {
                if (e.key === 'Escape') {
                  e.stopPropagation();
                  setEditingSheetId(null);
                }
              }}
            />
            <button
              type="submit"
              className="bc-tree-action-btn"
              disabled={renamingSheet || !editingSheetName.trim()}
              title="Guardar nombre"
            >
              ✓
            </button>
            <button
              type="button"
              className="bc-tree-action-btn"
              disabled={renamingSheet}
              title="Cancelar"
              onClick={() => setEditingSheetId(null)}
            >
              ✕
            </button>
          </form>
        ) : (
          <div className={`bc-tree-row ${isActive ? 'bc-tree-item-active' : ''}`}>
            <button
              type="button"
              className="bc-tree-item"
              style={{ paddingLeft: `${0.5 + node.depth * 0.85}rem` }}
              onClick={() => onNavigateSheet(node.summary.id)}
              title={`${node.summary.name} (${node.summary.id})`}
            >
              <span className={`bc-tree-badge mono ${isMacro ? 'bc-tree-macro' : 'bc-tree-detail'}`}>
                {isMacro ? 'M' : 'D'}
              </span>
              <span className="bc-tree-name">{node.summary.name}</span>
              <span className="bc-tree-count mono">{node.summary.nodeCount}n</span>
            </button>
            {canEdit && (onRenameSheet || canDelete) && (
              <div className="bc-tree-actions">
                {onRenameSheet && (
                  <button
                    type="button"
                    className="bc-tree-action-btn"
                    title={`Renombrar hoja ${node.summary.name}`}
                    aria-label={`Renombrar hoja ${node.summary.name}`}
                    onClick={(e) => {
                      e.stopPropagation();
                      setEditingSheetId(node.summary.id);
                      setEditingSheetName(node.summary.name);
                    }}
                  >
                    ✎
                  </button>
                )}
                {canDelete && (
                  <button
                    type="button"
                    className="bc-tree-action-btn bc-tree-action-danger"
                    title={`Eliminar hoja ${node.summary.name}`}
                    aria-label={`Eliminar hoja ${node.summary.name}`}
                    onClick={(e) => {
                      e.stopPropagation();
                      void onDeleteSheet?.(node.summary.id, node.summary.name);
                    }}
                  >
                    🗑
                  </button>
                )}
              </div>
            )}
          </div>
        )}
        {node.children.map(renderTreeNode)}
      </div>
    );
  };

  return (
    <aside className="bc-workbench-sidebar" aria-label="CAD Workbench">
      <div className="bc-workbench-tabs">
        <button
          type="button"
          className={`bc-workbench-tab ${tab === 'library' ? 'bc-workbench-tab-active' : ''}`}
          onClick={() => setTab('library')}
        >
          Librería
        </button>
        <button
          type="button"
          className={`bc-workbench-tab ${tab === 'sheets' ? 'bc-workbench-tab-active' : ''}`}
          onClick={() => setTab('sheets')}
        >
          Hojas ({topologies.length})
        </button>
      </div>

      {tab === 'sheets' ? (
        <div className="bc-workbench-body">
          {canEdit && (
            <div className="bc-sheet-actions">
              <button
                type="button"
                className="btn btn-primary btn-sm"
                style={{ width: '100%' }}
                onClick={() => setShowNewSheet((prev) => !prev)}
              >
                {showNewSheet ? 'Cancelar' : '+ Nueva Hoja'}
              </button>
              {showNewSheet && (
                <form className="bc-new-sheet-form" onSubmit={(e) => void handleSubmitNewSheet(e)}>
                  <input
                    type="text"
                    placeholder="Ej. Estudio 1, Sala Rack-2"
                    value={newSheetName}
                    autoFocus
                    onChange={(e) => setNewSheetName(e.target.value)}
                  />
                  <select
                    value={newSheetLevel}
                    onChange={(e) => setNewSheetLevel(e.target.value as TopologyViewLevel)}
                  >
                    <option value="Macro">Macro (Bloques)</option>
                    <option value="Detail">Detail (Equipos)</option>
                  </select>
                  <label className="bc-checkbox-row">
                    <input
                      type="checkbox"
                      checked={newSheetAsChild}
                      onChange={(e) => setNewSheetAsChild(e.target.checked)}
                    />
                    <span>Hija de la hoja actual</span>
                  </label>
                  <button type="submit" className="btn btn-secondary btn-sm" disabled={creatingSheet || !newSheetName.trim()}>
                    {creatingSheet ? 'Creando…' : 'Crear y abrir'}
                  </button>
                </form>
              )}
            </div>
          )}

          <div className="bc-sheet-tree">
            {sheetTree.length === 0 ? (
              <p className="muted-xs" style={{ padding: '0.5rem' }}>Sin hojas registradas.</p>
            ) : (
              sheetTree.map(renderTreeNode)
            )}
          </div>
        </div>
      ) : (
        <div className="bc-workbench-body">
          {canEdit ? (
            <>
              <div className="bc-palette-section-title">Arrastrar al esquema</div>
              <div className="bc-palette-grid">
                {PRIMITIVES.map((item) => (
                  <div
                    key={item.label}
                    className="bc-palette-card"
                    draggable
                    onDragStart={(e) => writeDragPayload(e, item.payload)}
                    onClick={() => onQuickAddPrimitive(item.payload)}
                    title={`${item.shortDesc} (arrastra al lienzo o clic)`}
                  >
                    <span className="bc-palette-icon">{item.icon}</span>
                    <div className="bc-palette-meta">
                      <span className="bc-palette-label">{item.label}</span>
                      <span className="bc-palette-desc">{item.shortDesc}</span>
                    </div>
                  </div>
                ))}
              </div>
            </>
          ) : (
            <p className="muted-xs" style={{ padding: '0.5rem' }}>Modo solo lectura.</p>
          )}

          <div className="bc-palette-section-title" style={{ marginTop: '0.6rem' }}>
            Equipos de planta ({filteredDevices.length})
          </div>
          <input
            type="search"
            className="bc-palette-search"
            placeholder="Buscar equipo…"
            value={search}
            onChange={(e) => setSearch(e.target.value)}
          />
          <div className="bc-filter-pills">
            <button
              type="button"
              className={`bc-filter-pill ${deviceFilter === 'unplaced' ? 'bc-filter-pill-active' : ''}`}
              onClick={() => setDeviceFilter('unplaced')}
            >
              Sin colocar
            </button>
            <button
              type="button"
              className={`bc-filter-pill ${deviceFilter === 'all' ? 'bc-filter-pill-active' : ''}`}
              onClick={() => setDeviceFilter('all')}
            >
              Todos
            </button>
          </div>

          <div className="bc-device-palette-list">
            {filteredDevices.length === 0 ? (
              <p className="muted-xs" style={{ padding: '0.35rem 0.25rem' }}>
                No hay equipos en este filtro.
              </p>
            ) : (
              filteredDevices.map((dev) => {
                const isPlaced = placedDeviceIds.has(dev.id);
                const statusCls =
                  dev.connectionState === 'Connected'
                    ? 'connected'
                    : dev.connectionState === 'Connecting' || dev.connectionState === 'Reconnecting'
                      ? 'warning'
                      : 'critical';
                return (
                  <div
                    key={dev.id}
                    className={`bc-device-palette-item ${isPlaced ? 'bc-device-placed' : ''}`}
                    draggable={canEdit && !isPlaced}
                    onDragStart={(e) => {
                      if (!canEdit || isPlaced) return;
                      writeDragPayload(e, { source: 'device', deviceId: dev.id });
                    }}
                    onClick={() => {
                      if (canEdit && !isPlaced) {
                        onQuickPlaceDevice(dev.id);
                      }
                    }}
                    title={isPlaced ? 'Ya está en esta hoja' : 'Arrastra al lienzo o haz clic para colocar'}
                  >
                    <span className={`flow-status-dot flow-status-${statusCls}`} />
                    <div className="bc-palette-meta">
                      <span className="bc-palette-label">{dev.name}</span>
                      <span className="bc-palette-desc mono">{dev.protocol}</span>
                    </div>
                    <span className="bc-placement-tag mono">{isPlaced ? 'EN HOJA' : '+'}</span>
                  </div>
                );
              })
            )}
          </div>
        </div>
      )}
    </aside>
  );
}
