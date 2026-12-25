import { useState } from 'react';
import type {
  CustomTableCellDefinition,
  CustomTableColumnDefinition,
  CustomTableConditionRule,
  CustomTableRowDefinition,
  TableCellDisplayMode,
  TableCellSourceType,
  TableConditionOperator,
  TableLedTone,
} from '../../../types/broadcast';
import type { WidgetRuntimeContext } from '../../registry/types';
import { evaluateTableCell } from './evaluateTableCell';

interface DataTableEditorModalProps {
  title: string;
  initialColumns: CustomTableColumnDefinition[];
  initialRows: CustomTableRowDefinition[];
  defaultDeviceId?: string | null;
  ctx: WidgetRuntimeContext;
  onSave: (columns: CustomTableColumnDefinition[], rows: CustomTableRowDefinition[]) => void;
  onClose: () => void;
}

const PROPERTY_OPTIONS: { value: string; label: string }[] = [
  { value: 'name', label: 'Nombre del equipo' },
  { value: 'ip', label: 'Dirección IP' },
  { value: 'endpoint', label: 'Endpoint completo (IP:Puerto)' },
  { value: 'connectionState', label: 'Estado de conexión' },
  { value: 'protocol', label: 'Protocolo' },
  { value: 'deviceType', label: 'Tipo de equipo' },
  { value: 'alarmsCount', label: 'Nº de alarmas activas' },
  { value: 'id', label: 'ID interno' },
];

const OPERATOR_OPTIONS: { value: TableConditionOperator; label: string }[] = [
  { value: 'Equals', label: '= (Igual)' },
  { value: 'NotEquals', label: '≠ (Distinto)' },
  { value: 'GreaterThan', label: '> (Mayor)' },
  { value: 'GreaterOrEqual', label: '>= (Mayor o igual)' },
  { value: 'LessThan', label: '< (Menor)' },
  { value: 'LessOrEqual', label: '<= (Menor o igual)' },
  { value: 'Contains', label: 'Contiene' },
];

const LED_TONE_OPTIONS: { value: TableLedTone; label: string }[] = [
  { value: 'Ok', label: 'Verde (OK)' },
  { value: 'Warning', label: 'Ámbar (Aviso)' },
  { value: 'Critical', label: 'Rojo (Crítico)' },
  { value: 'Off', label: 'Gris (Apagado)' },
];

function makeDefaultCell(deviceId?: string | null): CustomTableCellDefinition {
  return {
    sourceType: 'StaticText',
    staticText: '—',
    deviceId: deviceId || null,
    parameterId: null,
    propertyKey: 'name',
    displayMode: 'Value',
    defaultLedTone: 'Off',
    rules: [],
  };
}

export function DataTableEditorModal({
  title,
  initialColumns,
  initialRows,
  defaultDeviceId,
  ctx,
  onSave,
  onClose,
}: DataTableEditorModalProps) {
  const [columns, setColumns] = useState<CustomTableColumnDefinition[]>(() =>
    initialColumns.length > 0
      ? initialColumns
      : [
          { id: 'col-1', header: 'Equipo' },
          { id: 'col-2', header: 'IP' },
          { id: 'col-3', header: 'Estado' },
        ],
  );
  const [rows, setRows] = useState<CustomTableRowDefinition[]>(() =>
    initialRows.length > 0
      ? initialRows
      : [
          {
            id: 'row-1',
            cells: [
              {
                sourceType: 'DeviceProperty',
                deviceId: defaultDeviceId || ctx.devices[0]?.id || null,
                propertyKey: 'name',
                displayMode: 'Value',
              },
              {
                sourceType: 'DeviceProperty',
                deviceId: defaultDeviceId || ctx.devices[0]?.id || null,
                propertyKey: 'ip',
                displayMode: 'Value',
              },
              {
                sourceType: 'DeviceProperty',
                deviceId: defaultDeviceId || ctx.devices[0]?.id || null,
                propertyKey: 'connectionState',
                displayMode: 'Led',
                defaultLedTone: 'Critical',
                rules: [
                  {
                    operator: 'Equals',
                    value: 'Connected',
                    text: 'Online',
                    ledTone: 'Ok',
                  },
                ],
              },
            ],
          },
        ],
  );
  const [selectedCell, setSelectedCell] = useState<{ rowIdx: number; colIdx: number }>({
    rowIdx: 0,
    colIdx: 0,
  });
  const [copiedCell, setCopiedCell] = useState<CustomTableCellDefinition | null>(null);

  const handleAddColumn = () => {
    const newCol: CustomTableColumnDefinition = {
      id: `col-${Date.now().toString(36)}`,
      header: `Columna ${columns.length + 1}`,
    };
    setColumns((prev) => [...prev, newCol]);
    setRows((prev) =>
      prev.map((r) => ({
        ...r,
        cells: [...r.cells, makeDefaultCell(defaultDeviceId)],
      })),
    );
  };

  const handleRemoveColumn = (colIdx: number) => {
    if (columns.length <= 1) return;
    setColumns((prev) => prev.filter((_, i) => i !== colIdx));
    setRows((prev) =>
      prev.map((r) => ({
        ...r,
        cells: r.cells.filter((_, i) => i !== colIdx),
      })),
    );
    setSelectedCell((prev) => ({
      rowIdx: prev.rowIdx,
      colIdx: Math.max(0, Math.min(prev.colIdx, columns.length - 2)),
    }));
  };

  const handleAddRow = () => {
    const newRow: CustomTableRowDefinition = {
      id: `row-${Date.now().toString(36)}`,
      cells: columns.map(() => makeDefaultCell(defaultDeviceId)),
    };
    setRows((prev) => [...prev, newRow]);
    setSelectedCell({ rowIdx: rows.length, colIdx: 0 });
  };

  const handleRemoveRow = (rowIdx: number) => {
    setRows((prev) => prev.filter((_, i) => i !== rowIdx));
    setSelectedCell((prev) => ({
      rowIdx: Math.max(0, Math.min(prev.rowIdx, rows.length - 2)),
      colIdx: prev.colIdx,
    }));
  };

  const activeRow = rows[selectedCell.rowIdx];
  const activeCell: CustomTableCellDefinition | undefined =
    activeRow?.cells[selectedCell.colIdx];

  const updateActiveCell = (patch: Partial<CustomTableCellDefinition>) => {
    setRows((prev) =>
      prev.map((r, rIdx) => {
        if (rIdx !== selectedCell.rowIdx) return r;
        const nextCells = columns.map((_, cIdx) => {
          const existing = r.cells[cIdx] ?? makeDefaultCell(defaultDeviceId);
          return cIdx === selectedCell.colIdx ? { ...existing, ...patch } : existing;
        });
        return { ...r, cells: nextCells };
      }),
    );
  };

  const activeCellDevId =
    activeCell?.deviceId || defaultDeviceId || ctx.devices[0]?.id || '';
  const activeDeviceParams = ctx.parametersByDevice[activeCellDevId] ?? [];

  const handleAddRule = () => {
    if (!activeCell) return;
    const nextRule: CustomTableConditionRule = {
      operator: 'Equals',
      value: '',
      text: '',
      ledTone: activeCell.displayMode === 'Led' ? 'Ok' : null,
      color: null,
    };
    updateActiveCell({ rules: [...(activeCell.rules ?? []), nextRule] });
  };

  const updateRule = (ruleIdx: number, patch: Partial<CustomTableConditionRule>) => {
    if (!activeCell) return;
    const rules = (activeCell.rules ?? []).map((r, i) =>
      i === ruleIdx ? { ...r, ...patch } : r,
    );
    updateActiveCell({ rules });
  };

  const removeRule = (ruleIdx: number) => {
    if (!activeCell) return;
    updateActiveCell({
      rules: (activeCell.rules ?? []).filter((_, i) => i !== ruleIdx),
    });
  };

  return (
    <div className="modal-backdrop" role="dialog" aria-modal="true" aria-label={`Editor de tabla: ${title}`}>
      <div className="modal-card cp-table-modal">
        <div className="modal-header">
          <div>
            <h2>Editor de Tabla Personalizada — {title}</h2>
            <p className="muted-xs">
              Define columnas, filas, fuentes (texto fijo, variable de equipo, propiedad/IP) y reglas condicionales o LEDs.
            </p>
          </div>
          <button type="button" className="btn btn-secondary btn-sm" onClick={onClose}>
            Cerrar
          </button>
        </div>

        <div className="cp-table-editor-layout">
          <div className="cp-table-editor-grid-pane">
            <div className="cp-table-editor-toolbar">
              <button type="button" className="btn btn-secondary btn-sm" onClick={handleAddColumn}>
                + Columna
              </button>
              <button type="button" className="btn btn-secondary btn-sm" onClick={handleAddRow}>
                + Fila
              </button>
            </div>

            <div className="cp-table-editor-scroll">
              <table className="cp-mini-table cp-editor-table">
                <thead>
                  <tr>
                    <th style={{ width: 34 }}>#</th>
                    {columns.map((col, cIdx) => (
                      <th key={col.id}>
                        <div className="cp-col-header-edit">
                          <input
                            type="text"
                            value={col.header}
                            aria-label={`Cabecera columna ${cIdx + 1}`}
                            onChange={(e) =>
                              setColumns((prev) =>
                                prev.map((c, i) =>
                                  i === cIdx ? { ...c, header: e.target.value } : c,
                                ),
                              )
                            }
                          />
                          {columns.length > 1 && (
                            <button
                              type="button"
                              className="btn btn-danger btn-xs"
                              title="Eliminar columna"
                              onClick={() => handleRemoveColumn(cIdx)}
                            >
                              ✕
                            </button>
                          )}
                        </div>
                      </th>
                    ))}
                    <th style={{ width: 36 }} />
                  </tr>
                </thead>
                <tbody>
                  {rows.map((row, rIdx) => (
                    <tr key={row.id}>
                      <td className="mono muted-xs">{rIdx + 1}</td>
                      {columns.map((col, cIdx) => {
                        const cell = row.cells[cIdx] ?? makeDefaultCell(defaultDeviceId);
                        const evaluated = evaluateTableCell(cell, ctx, defaultDeviceId);
                        const isSelected =
                          selectedCell.rowIdx === rIdx && selectedCell.colIdx === cIdx;
                        return (
                          <td
                            key={col.id}
                            className={`cp-editor-cell ${isSelected ? 'is-selected' : ''}`}
                            onClick={() => setSelectedCell({ rowIdx: rIdx, colIdx: cIdx })}
                          >
                            {evaluated.ledTone ? (
                              <span className="cp-table-led-cell">
                                <span
                                  className={`cp-led cp-led-${evaluated.ledTone.toLowerCase()}`}
                                />
                                <span>{evaluated.text || evaluated.ledTone}</span>
                              </span>
                            ) : (
                              <span>{evaluated.text}</span>
                            )}
                          </td>
                        );
                      })}
                      <td>
                        <button
                          type="button"
                          className="btn btn-danger btn-xs"
                          title="Eliminar fila"
                          onClick={() => handleRemoveRow(rIdx)}
                        >
                          ✕
                        </button>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </div>

          <aside className="cp-table-cell-inspector">
            <div className="cp-rules-header">
              <h3>
                Celda F{selectedCell.rowIdx + 1} · C{selectedCell.colIdx + 1}
              </h3>
              {activeCell && (
                <div className="cp-cell-copy-actions">
                  <button
                    type="button"
                    className="btn btn-secondary btn-xs"
                    title="Copiar fuente, modo y reglas de esta celda"
                    onClick={() => setCopiedCell(structuredClone(activeCell))}
                  >
                    Copiar celda
                  </button>
                  <button
                    type="button"
                    className="btn btn-secondary btn-xs"
                    disabled={!copiedCell}
                    title="Pegar fuente, modo y reglas en esta celda"
                    onClick={() => {
                      if (!copiedCell) return;
                      updateActiveCell(structuredClone(copiedCell));
                    }}
                  >
                    Pegar celda
                  </button>
                </div>
              )}
            </div>
            {!activeCell ? (
              <p className="muted-xs">Selecciona o añade una fila para editar sus celdas.</p>
            ) : (
              <>
                <label>
                  Origen del dato
                  <select
                    value={activeCell.sourceType}
                    onChange={(e) =>
                      updateActiveCell({ sourceType: e.target.value as TableCellSourceType })
                    }
                  >
                    <option value="StaticText">Texto fijo descriptivo</option>
                    <option value="DeviceParameter">Variable de equipo físico</option>
                    <option value="DeviceProperty">Configuración / Estado en app (IP, etc.)</option>
                  </select>
                </label>

                {activeCell.sourceType === 'StaticText' && (
                  <label>
                    Texto
                    <input
                      type="text"
                      value={activeCell.staticText ?? ''}
                      onChange={(e) => updateActiveCell({ staticText: e.target.value })}
                    />
                  </label>
                )}

                {activeCell.sourceType !== 'StaticText' && (
                  <label>
                    Equipo
                    <select
                      value={activeCell.deviceId ?? ''}
                      onChange={(e) =>
                        updateActiveCell({
                          deviceId: e.target.value || null,
                          parameterId: null,
                        })
                      }
                    >
                      <option value="">— Equipo del widget —</option>
                      {ctx.devices.map((d) => (
                        <option key={d.id} value={d.id}>
                          {d.name} ({d.endpoint})
                        </option>
                      ))}
                    </select>
                  </label>
                )}

                {activeCell.sourceType === 'DeviceParameter' && (
                  <>
                    <label>
                      Variable
                      <select
                        value={activeCell.parameterId ?? ''}
                        onChange={(e) =>
                          updateActiveCell({ parameterId: e.target.value || null })
                        }
                      >
                        <option value="">Seleccionar variable…</option>
                        {activeDeviceParams.map((p) => (
                          <option key={p.id} value={p.id}>
                            {p.name} ({p.id})
                          </option>
                        ))}
                      </select>
                    </label>
                    <label>
                      Unidad (opcional)
                      <input
                        type="text"
                        value={activeCell.unit ?? ''}
                        placeholder="Auto"
                        onChange={(e) => updateActiveCell({ unit: e.target.value || null })}
                      />
                    </label>
                  </>
                )}

                {activeCell.sourceType === 'DeviceProperty' && (
                  <label>
                    Propiedad de configuración / estado
                    <select
                      value={activeCell.propertyKey ?? 'name'}
                      onChange={(e) => updateActiveCell({ propertyKey: e.target.value })}
                    >
                      {PROPERTY_OPTIONS.map((opt) => (
                        <option key={opt.value} value={opt.value}>
                          {opt.label}
                        </option>
                      ))}
                    </select>
                  </label>
                )}

                <label>
                  Visualización
                  <select
                    value={activeCell.displayMode}
                    onChange={(e) =>
                      updateActiveCell({ displayMode: e.target.value as TableCellDisplayMode })
                    }
                  >
                    <option value="Value">Valor directo</option>
                    <option value="ConditionalText">Texto condicional</option>
                    <option value="Led">Simulación de LED condicional</option>
                  </select>
                </label>

                {activeCell.displayMode === 'Led' && (
                  <div className="form-row">
                    <label>
                      LED por defecto
                      <select
                        value={activeCell.defaultLedTone ?? 'Off'}
                        onChange={(e) =>
                          updateActiveCell({ defaultLedTone: e.target.value as TableLedTone })
                        }
                      >
                        {LED_TONE_OPTIONS.map((opt) => (
                          <option key={opt.value} value={opt.value}>
                            {opt.label}
                          </option>
                        ))}
                      </select>
                    </label>
                    <label>
                      Texto por defecto
                      <input
                        type="text"
                        value={activeCell.defaultText ?? ''}
                        placeholder="Opcional"
                        onChange={(e) =>
                          updateActiveCell({ defaultText: e.target.value || null })
                        }
                      />
                    </label>
                  </div>
                )}

                {activeCell.displayMode === 'ConditionalText' && (
                  <label>
                    Texto si no cumple ninguna regla
                    <input
                      type="text"
                      value={activeCell.defaultText ?? ''}
                      placeholder="Vacío = valor original"
                      onChange={(e) =>
                        updateActiveCell({ defaultText: e.target.value || null })
                      }
                    />
                  </label>
                )}

                <div className="cp-rules-section">
                  <div className="cp-rules-header">
                    <strong>Reglas condicionales</strong>
                    <button type="button" className="btn btn-secondary btn-xs" onClick={handleAddRule}>
                      + Regla
                    </button>
                  </div>
                  {(activeCell.rules ?? []).map((rule, rIdx) => (
                    <div key={rIdx} className="cp-rule-card">
                      <div className="form-row">
                        <select
                          aria-label={`Operador regla ${rIdx + 1}`}
                          value={rule.operator}
                          onChange={(e) =>
                            updateRule(rIdx, { operator: e.target.value as TableConditionOperator })
                          }
                        >
                          {OPERATOR_OPTIONS.map((op) => (
                            <option key={op.value} value={op.value}>
                              {op.label}
                            </option>
                          ))}
                        </select>
                        <input
                          type="text"
                          aria-label={`Valor regla ${rIdx + 1}`}
                          placeholder="Valor"
                          value={rule.value}
                          onChange={(e) => updateRule(rIdx, { value: e.target.value })}
                        />
                        <button
                          type="button"
                          className="btn btn-danger btn-xs"
                          onClick={() => removeRule(rIdx)}
                        >
                          ✕
                        </button>
                      </div>
                      <div className="form-row">
                        <input
                          type="text"
                          placeholder="Texto mostrado"
                          value={rule.text ?? ''}
                          onChange={(e) => updateRule(rIdx, { text: e.target.value || null })}
                        />
                        {activeCell.displayMode === 'Led' ? (
                          <select
                            aria-label={`Color LED regla ${rIdx + 1}`}
                            value={rule.ledTone ?? 'Ok'}
                            onChange={(e) =>
                              updateRule(rIdx, { ledTone: e.target.value as TableLedTone })
                            }
                          >
                            {LED_TONE_OPTIONS.map((opt) => (
                              <option key={opt.value} value={opt.value}>
                                {opt.label}
                              </option>
                            ))}
                          </select>
                        ) : (
                          <input
                            type="color"
                            aria-label={`Color texto regla ${rIdx + 1}`}
                            value={rule.color || '#e2e8f0'}
                            onChange={(e) => updateRule(rIdx, { color: e.target.value })}
                          />
                        )}
                      </div>
                    </div>
                  ))}
                </div>
              </>
            )}
          </aside>
        </div>

        <div className="modal-footer">
          <button type="button" className="btn btn-secondary" onClick={onClose}>
            Cancelar
          </button>
          <button
            type="button"
            className="btn btn-primary"
            onClick={() => {
              onSave(columns, rows);
              onClose();
            }}
          >
            Aplicar tabla
          </button>
        </div>
      </div>
    </div>
  );
}
