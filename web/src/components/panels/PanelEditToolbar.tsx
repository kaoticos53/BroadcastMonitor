import type {
  CustomPanelDefinition,
  CustomWidgetType,
  DeviceBlueprint,
  PanelLayoutMode,
  PanelScope,
} from '../../types/broadcast';
import type { CanvasAlignAction } from './canvasLayoutUtils';

export const WIDGET_TYPES: { type: CustomWidgetType; label: string; defaultTitle: string }[] = [
  { type: 'KpiGauge', label: '+ KPI / Gauge', defaultTitle: 'Medidor' },
  { type: 'TimeseriesChart', label: '+ Gráfica', defaultTitle: 'Histórico' },
  { type: 'DualAreaChart', label: '+ Gráfica RX/TX', defaultTitle: 'Tráfico RX/TX' },
  { type: 'DataTable', label: '+ Tabla Datos', defaultTitle: 'Parámetros' },
  { type: 'AlarmLed', label: '+ Alarmas / LED', defaultTitle: 'Estado Alarmas' },
  { type: 'ActionButton', label: '+ Botón Acción', defaultTitle: 'Ejecutar Acción' },
  { type: 'RouterMini', label: '+ Mini-Matriz', defaultTitle: 'Control Matriz' },
  { type: 'PowerSummary', label: '+ Energía / SAI', defaultTitle: 'Resumen SAI' },
  { type: 'SwitchPortStrip', label: '+ Puertos Switch', defaultTitle: 'Puertos Switch' },
  { type: 'HealthHeartbeat', label: '+ Salud / Latido', defaultTitle: 'Estado Equipo' },
  { type: 'SignalPathMini', label: '+ Ruta Señal', defaultTitle: 'Ruta Signal Flow' },
  { type: 'ClockWidget', label: '+ Reloj MCR', defaultTitle: 'Reloj' },
  { type: 'GroupFrame', label: '+ Marco / Grupo', defaultTitle: 'RACK / ZONA' },
  { type: 'SectionHeader', label: '+ Cabecera Texto', defaultTitle: 'SECCIÓN' },
  { type: 'NavLinkButton', label: '+ Botón Navegación', defaultTitle: 'Ir a Vista' },
];

interface PanelEditToolbarProps {
  activePanel: CustomPanelDefinition;
  blueprints: DeviceBlueprint[];
  canUndo: boolean;
  canRedo: boolean;
  selectedCount: number;
  showGrid: boolean;
  onUpdatePanel: (patch: Partial<CustomPanelDefinition>) => void;
  onAddWidget: (type: CustomWidgetType, title: string) => void;
  onUndo: () => void;
  onRedo: () => void;
  onDuplicate: () => void;
  onToggleGrid: (show: boolean) => void;
  onAlign: (action: CanvasAlignAction) => void;
}

export function PanelEditToolbar({
  activePanel,
  blueprints,
  canUndo,
  canRedo,
  selectedCount,
  showGrid,
  onUpdatePanel,
  onAddWidget,
  onUndo,
  onRedo,
  onDuplicate,
  onToggleGrid,
  onAlign,
}: PanelEditToolbarProps) {
  return (
    <div className="cp-edit-bar">
      <div className="cp-edit-meta">
        <input
          type="text"
          value={activePanel.name}
          aria-label="Nombre del panel"
          onChange={(e) => onUpdatePanel({ name: e.target.value })}
        />
        <select
          aria-label="Modo de layout"
          value={activePanel.layoutMode}
          onChange={(e) =>
            onUpdatePanel({ layoutMode: e.target.value as PanelLayoutMode })
          }
        >
          <option value="Grid">Layout: Grid 12-Col</option>
          <option value="Canvas">Layout: Canvas Libre (16px)</option>
        </select>
        <select
          aria-label="Ámbito del panel"
          value={activePanel.scope}
          onChange={(e) =>
            onUpdatePanel({ scope: e.target.value as PanelScope })
          }
        >
          <option value="Device">Por Equipo</option>
          <option value="Global">Global Multi-Equipo</option>
        </select>
        <select
          aria-label="Plantilla de equipo asociada"
          value={activePanel.blueprintId ?? ''}
          onChange={(e) =>
            onUpdatePanel({ blueprintId: e.target.value || null })
          }
        >
          <option value="">Sin plantilla asociada</option>
          {blueprints.map((bp) => (
            <option key={bp.id} value={bp.id}>
              {bp.name}
            </option>
          ))}
        </select>
      </div>
      <div className="cp-widget-palette">
        {WIDGET_TYPES.map((wt) => (
          <button
            key={wt.type}
            type="button"
            className="btn btn-secondary btn-xs"
            onClick={() => onAddWidget(wt.type, wt.defaultTitle)}
          >
            {wt.label}
          </button>
        ))}
        <span className="cp-toolbar-sep" />
        <button
          type="button"
          className="btn btn-secondary btn-xs"
          disabled={!canUndo}
          onClick={onUndo}
          title="Deshacer (Ctrl+Z)"
        >
          ↶ Deshacer
        </button>
        <button
          type="button"
          className="btn btn-secondary btn-xs"
          disabled={!canRedo}
          onClick={onRedo}
          title="Rehacer (Ctrl+Y)"
        >
          ↷ Rehacer
        </button>
        <button
          type="button"
          className="btn btn-secondary btn-xs"
          disabled={selectedCount === 0}
          onClick={onDuplicate}
          title="Duplicar seleccionado (Ctrl+D)"
        >
          ⧉ Duplicar
        </button>
        {activePanel.layoutMode === 'Canvas' && (
          <>
            <label className="cp-grid-toggle">
              <input
                type="checkbox"
                checked={showGrid}
                onChange={(e) => onToggleGrid(e.target.checked)}
              />
              <span>Rejilla 16px</span>
            </label>
            {selectedCount >= 2 && (
              <div className="cp-align-group" role="group" aria-label="Alineación Canvas">
                <button type="button" className="btn btn-secondary btn-xs" onClick={() => onAlign('left')} title="Alinear izquierda">
                  ◧ Izq
                </button>
                <button type="button" className="btn btn-secondary btn-xs" onClick={() => onAlign('right')} title="Alinear derecha">
                  ◨ Der
                </button>
                <button type="button" className="btn btn-secondary btn-xs" onClick={() => onAlign('top')} title="Alinear arriba">
                  ⬒ Arriba
                </button>
                <button type="button" className="btn btn-secondary btn-xs" onClick={() => onAlign('bottom')} title="Alinear abajo">
                  ⬓ Abajo
                </button>
                <button type="button" className="btn btn-secondary btn-xs" onClick={() => onAlign('matchWidth')} title="Igualar ancho">
                  ↔ Ancho
                </button>
                <button type="button" className="btn btn-secondary btn-xs" onClick={() => onAlign('matchHeight')} title="Igualar alto">
                  ↕ Alto
                </button>
                {selectedCount >= 3 && (
                  <>
                    <button type="button" className="btn btn-secondary btn-xs" onClick={() => onAlign('distributeH')} title="Distribuir horizontalmente">
                      ⋯ Dist H
                    </button>
                    <button type="button" className="btn btn-secondary btn-xs" onClick={() => onAlign('distributeV')} title="Distribuir verticalmente">
                      ⋮ Dist V
                    </button>
                  </>
                )}
              </div>
            )}
          </>
        )}
      </div>
    </div>
  );
}
