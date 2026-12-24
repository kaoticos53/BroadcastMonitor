import { useEffect, useMemo, useRef, useState } from 'react';
import type { DeviceSummary, TopologyNodeKind } from '../../types/broadcast';

export interface QuickAddSelection {
  source: 'primitive' | 'device';
  kind?: TopologyNodeKind;
  direction?: 'Input' | 'Output';
  label?: string;
  deviceId?: string;
}

interface CanvasQuickAddMenuProps {
  screenX: number;
  screenY: number;
  flowX: number;
  flowY: number;
  unplacedDevices: DeviceSummary[];
  onClose: () => void;
  onSelect: (selection: QuickAddSelection, flowX: number, flowY: number) => void;
}

const STATIC_ITEMS: { key: string; label: string; desc: string; icon: string; selection: QuickAddSelection }[] = [
  { key: 'sub', label: 'Bloque Subsistema', desc: 'Macro con subdiagrama', icon: '⊞', selection: { source: 'primitive', kind: 'Subsystem', label: 'NUEVO BLOQUE' } },
  { key: 'in', label: 'Puerto IN (Sheet IN)', desc: 'Entrada externa', icon: '▶', selection: { source: 'primitive', kind: 'OffPageConnector', direction: 'Input', label: 'PORT IN' } },
  { key: 'out', label: 'Puerto OUT (Sheet OUT)', desc: 'Salida externa', icon: '◀', selection: { source: 'primitive', kind: 'OffPageConnector', direction: 'Output', label: 'PORT OUT' } },
  { key: 'room', label: 'Sala / Zona', desc: 'Contenedor físico', icon: '▢', selection: { source: 'primitive', kind: 'Group', label: 'SALA' } },
  { key: 'src', label: 'Fuente Virtual', desc: 'Origen sin driver', icon: '●', selection: { source: 'primitive', kind: 'VirtualSource', label: 'CAM' } },
  { key: 'dst', label: 'Destino Virtual', desc: 'Destino externo', icon: '◎', selection: { source: 'primitive', kind: 'VirtualDestination', label: 'TX' } },
];

export function CanvasQuickAddMenu({
  screenX,
  screenY,
  flowX,
  flowY,
  unplacedDevices,
  onClose,
  onSelect,
}: CanvasQuickAddMenuProps) {
  const [query, setQuery] = useState('');
  const menuRef = useRef<HTMLDivElement | null>(null);

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        e.preventDefault();
        onClose();
      }
    };
    const onMouseDown = (e: MouseEvent) => {
      if (menuRef.current && !menuRef.current.contains(e.target as Node)) {
        onClose();
      }
    };
    window.addEventListener('keydown', onKey);
    document.addEventListener('mousedown', onMouseDown);
    return () => {
      window.removeEventListener('keydown', onKey);
      document.removeEventListener('mousedown', onMouseDown);
    };
  }, [onClose]);

  const items = useMemo(() => {
    const q = query.trim().toLowerCase();
    const statics = STATIC_ITEMS.filter(
      (i) => !q || i.label.toLowerCase().includes(q) || i.desc.toLowerCase().includes(q),
    );
    const devs = unplacedDevices
      .filter((d) => !q || d.name.toLowerCase().includes(q) || d.protocol.toLowerCase().includes(q))
      .slice(0, 8)
      .map((d) => ({
        key: `dev-${d.id}`,
        label: d.name,
        desc: d.protocol,
        icon: '⠿',
        selection: { source: 'device' as const, deviceId: d.id },
      }));
    return [...statics, ...devs];
  }, [query, unplacedDevices]);

  const left = Math.max(10, Math.min(screenX, (typeof window !== 'undefined' ? window.innerWidth : 1280) - 270));
  const top = Math.max(10, Math.min(screenY, (typeof window !== 'undefined' ? window.innerHeight : 720) - 340));

  return (
    <div
      ref={menuRef}
      role="dialog"
      aria-label="Añadir elemento al esquema"
      className="bc-quickadd-menu"
      style={{ left, top }}
      onContextMenu={(e) => e.preventDefault()}
    >
      <input
        type="text"
        autoFocus
        className="bc-quickadd-search"
        placeholder="Añadir bloque, puerto o equipo…"
        value={query}
        onChange={(e) => setQuery(e.target.value)}
        onKeyDown={(e) => {
          if (e.key === 'Enter' && items.length > 0) {
            onSelect(items[0].selection, flowX, flowY);
            onClose();
          }
        }}
      />
      <div className="bc-quickadd-list">
        {items.length === 0 ? (
          <div className="muted-xs" style={{ padding: '0.45rem' }}>Sin coincidencias</div>
        ) : (
          items.map((item) => (
            <button
              key={item.key}
              type="button"
              className="bc-quickadd-item"
              onClick={() => {
                onSelect(item.selection, flowX, flowY);
                onClose();
              }}
            >
              <span className="bc-quickadd-icon">{item.icon}</span>
              <div className="bc-palette-meta">
                <span className="bc-palette-label">{item.label}</span>
                <span className="bc-palette-desc">{item.desc}</span>
              </div>
            </button>
          ))
        )}
      </div>
    </div>
  );
}
