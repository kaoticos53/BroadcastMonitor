import { useMemo } from 'react';
import type {
  WidgetInspectorProps,
  WidgetPlugin,
  WidgetRendererProps,
} from '../../registry/types';
import { evaluateTableCell } from './evaluateTableCell';

export function DataTableWidget({ widget, ctx }: WidgetRendererProps) {
  const deviceId = widget.binding.deviceId ?? '';
  const params = ctx.parametersByDevice[deviceId] ?? [];
  const customCols = widget.tableColumns ?? [];
  const customRows = widget.tableRows ?? [];

  const prefix = (widget.binding.parameterPrefix ?? '').trim().toLowerCase();
  const autoRows = useMemo(() => {
    const filtered = prefix
      ? params.filter(
          (p) => p.id.toLowerCase().includes(prefix) || p.name.toLowerCase().includes(prefix),
        )
      : params;
    return filtered.slice(0, 20);
  }, [params, prefix]);

  if (customCols.length > 0) {
    return (
      <div className="cp-table-wrap">
        <table className="cp-mini-table">
          <thead>
            <tr>
              {customCols.map((col) => (
                <th key={col.id} style={col.width ? { width: col.width } : undefined}>
                  {col.header}
                </th>
              ))}
            </tr>
          </thead>
          <tbody>
            {customRows.length === 0 ? (
              <tr>
                <td colSpan={customCols.length} className="muted-xs">
                  Sin filas definidas.
                </td>
              </tr>
            ) : (
              customRows.map((row) => (
                <tr key={row.id}>
                  {customCols.map((col, idx) => {
                    const cell = row.cells[idx] ?? {
                      sourceType: 'StaticText',
                      staticText: '',
                      displayMode: 'Value',
                    };
                    const evaluated = evaluateTableCell(cell, ctx, widget.binding.deviceId);
                    return (
                      <td
                        key={col.id}
                        style={evaluated.color ? { color: evaluated.color } : undefined}
                      >
                        {evaluated.ledTone ? (
                          <span className="cp-table-led-cell">
                            <span className={`cp-led cp-led-${evaluated.ledTone.toLowerCase()}`} />
                            {evaluated.text ? <span>{evaluated.text}</span> : null}
                          </span>
                        ) : (
                          <span className={cell.sourceType !== 'StaticText' ? 'mono' : undefined}>
                            {evaluated.text}
                          </span>
                        )}
                      </td>
                    );
                  })}
                </tr>
              ))
            )}
          </tbody>
        </table>
      </div>
    );
  }

  if (autoRows.length === 0) {
    return <div className="cp-empty-widget muted-xs">Sin parámetros para mostrar.</div>;
  }

  return (
    <div className="cp-table-wrap">
      <table className="cp-mini-table">
        <thead>
          <tr>
            <th>Variable</th>
            <th>Valor</th>
          </tr>
        </thead>
        <tbody>
          {autoRows.map((p) => (
            <tr key={p.id}>
              <td title={p.id}>{p.name}</td>
              <td className="mono">
                {String(p.value ?? '—')}
                {p.unit ? ` ${p.unit}` : ''}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

function DataTableInspector({ widget, onUpdateWidget, onOpenTableEditor }: WidgetInspectorProps) {
  const hasCustomColumns = Boolean(widget.tableColumns && widget.tableColumns.length > 0);

  return (
    <>
      <label>
        Modo de tabla
        <select
          value={hasCustomColumns ? 'custom' : 'auto'}
          onChange={(e) => {
            if (e.target.value === 'auto') {
              onUpdateWidget(widget.id, {
                tableColumns: null,
                tableRows: null,
              });
            } else {
              onOpenTableEditor?.(widget.id);
            }
          }}
        >
          <option value="auto">Automática (parámetros del equipo)</option>
          <option value="custom">Personalizada (columnas, celdas y LEDs)</option>
        </select>
      </label>
      {hasCustomColumns ? (
        <button
          type="button"
          className="btn btn-primary btn-sm"
          onClick={() => onOpenTableEditor?.(widget.id)}
        >
          Configurar columnas y celdas ({widget.tableColumns?.length ?? 0} col ·{' '}
          {widget.tableRows?.length ?? 0} filas)
        </button>
      ) : (
        <label>
          Filtro prefijo de variable (opcional)
          <input
            type="text"
            value={widget.binding.parameterPrefix ?? ''}
            placeholder="Ej. sfp_ o ups_"
            onChange={(e) =>
              onUpdateWidget(widget.id, {
                binding: {
                  ...widget.binding,
                  parameterPrefix: e.target.value || null,
                },
              })
            }
          />
        </label>
      )}
    </>
  );
}

export const dataTableWidget: WidgetPlugin = {
  type: 'DataTable',
  label: '+ Tabla Datos',
  defaultTitle: 'Parámetros',
  category: 'telemetry',
  defaultGrid: { colSpan: 6, rowSpan: 1 },
  defaultCanvas: { width: 304, height: 192 },
  Renderer: DataTableWidget,
  Inspector: DataTableInspector,
};
