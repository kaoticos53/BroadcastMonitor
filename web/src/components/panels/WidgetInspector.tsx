import type {
  CustomPanelDefinition,
  CustomWidgetDefinition,
  PanelLayoutMode,
} from '../../types/broadcast';
import type { WidgetRuntimeContext } from './WidgetRegistry';

interface WidgetInspectorProps {
  widget: CustomWidgetDefinition;
  selectedCount: number;
  layoutMode: PanelLayoutMode;
  panels: CustomPanelDefinition[];
  runtime: WidgetRuntimeContext;
  hasCopiedStyle: boolean;
  onUpdateWidget: (widgetId: string, patch: Partial<CustomWidgetDefinition>) => void;
  onCopyStyle: () => void;
  onPasteStyle: () => void;
  onOpenTableEditor: (widgetId: string) => void;
}

export function WidgetInspector({
  widget: selectedWidget,
  selectedCount,
  layoutMode,
  panels,
  runtime,
  hasCopiedStyle,
  onUpdateWidget,
  onCopyStyle,
  onPasteStyle,
  onOpenTableEditor,
}: WidgetInspectorProps) {
  const inspectorDeviceParams =
    (selectedWidget.binding.deviceId
      ? runtime.parametersByDevice[selectedWidget.binding.deviceId]
      : []) ?? [];

  return (
    <aside className="cp-widget-inspector" aria-label="Propiedades del Widget">
      <div className="cp-rules-header">
        <h3>
          Widget: {selectedWidget.title}
          {selectedCount > 1 ? ` (+${selectedCount - 1})` : ''}
        </h3>
        <div className="cp-cell-copy-actions">
          <button
            type="button"
            className="btn btn-secondary btn-xs"
            title="Copiar color, unidad y umbrales"
            onClick={onCopyStyle}
          >
            Copiar estilo
          </button>
          <button
            type="button"
            className="btn btn-secondary btn-xs"
            disabled={!hasCopiedStyle}
            title="Pegar estilo y umbrales en el widget seleccionado"
            onClick={onPasteStyle}
          >
            Pegar estilo
          </button>
        </div>
      </div>
      <label>
        Título
        <input
          type="text"
          value={selectedWidget.title}
          onChange={(e) => onUpdateWidget(selectedWidget.id, { title: e.target.value })}
        />
      </label>
      <label>
        Equipo origen
        <select
          value={selectedWidget.binding.deviceId ?? ''}
          onChange={(e) =>
            onUpdateWidget(selectedWidget.id, {
              binding: { ...selectedWidget.binding, deviceId: e.target.value || null },
            })
          }
        >
          <option value="">— Global / Ninguno —</option>
          {runtime.devices.map((d) => (
            <option key={d.id} value={d.id}>
              {d.name} ({d.protocol})
            </option>
          ))}
        </select>
      </label>

      {(selectedWidget.type === 'KpiGauge' ||
        selectedWidget.type === 'TimeseriesChart') && (
        <>
          <label>
            Variable / Parámetro (SNMP / Protocolo)
            <select
              value={selectedWidget.binding.parameterId ?? ''}
              onChange={(e) =>
                onUpdateWidget(selectedWidget.id, {
                  binding: {
                    ...selectedWidget.binding,
                    parameterId: e.target.value || null,
                  },
                })
              }
            >
              <option value="">Seleccionar variable…</option>
              {inspectorDeviceParams.map((p) => (
                <option key={p.id} value={p.id}>
                  {p.name} ({p.id})
                </option>
              ))}
            </select>
          </label>
          <div className="form-row">
            <label>
              Aviso (&gt;=)
              <input
                type="number"
                value={selectedWidget.warningThreshold ?? ''}
                onChange={(e) =>
                  onUpdateWidget(selectedWidget.id, {
                    warningThreshold:
                      e.target.value === '' ? null : Number(e.target.value),
                  })
                }
              />
            </label>
            <label>
              Crítico (&gt;=)
              <input
                type="number"
                value={selectedWidget.criticalThreshold ?? ''}
                onChange={(e) =>
                  onUpdateWidget(selectedWidget.id, {
                    criticalThreshold:
                      e.target.value === '' ? null : Number(e.target.value),
                  })
                }
              />
            </label>
          </div>
        </>
      )}

      {selectedWidget.type === 'DataTable' && (
        <>
          <label>
            Modo de tabla
            <select
              value={
                selectedWidget.tableColumns && selectedWidget.tableColumns.length > 0
                  ? 'custom'
                  : 'auto'
              }
              onChange={(e) => {
                if (e.target.value === 'auto') {
                  onUpdateWidget(selectedWidget.id, {
                    tableColumns: null,
                    tableRows: null,
                  });
                } else {
                  onOpenTableEditor(selectedWidget.id);
                }
              }}
            >
              <option value="auto">Automática (parámetros del equipo)</option>
              <option value="custom">Personalizada (columnas, celdas y LEDs)</option>
            </select>
          </label>
          {selectedWidget.tableColumns && selectedWidget.tableColumns.length > 0 ? (
            <button
              type="button"
              className="btn btn-primary btn-sm"
              onClick={() => onOpenTableEditor(selectedWidget.id)}
            >
              Configurar columnas y celdas ({selectedWidget.tableColumns.length} col ·{' '}
              {selectedWidget.tableRows?.length ?? 0} filas)
            </button>
          ) : (
            <label>
              Filtro prefijo de variable (opcional)
              <input
                type="text"
                value={selectedWidget.binding.parameterPrefix ?? ''}
                placeholder="Ej. sfp_ o ups_"
                onChange={(e) =>
                  onUpdateWidget(selectedWidget.id, {
                    binding: {
                      ...selectedWidget.binding,
                      parameterPrefix: e.target.value || null,
                    },
                  })
                }
              />
            </label>
          )}
        </>
      )}

      {selectedWidget.type === 'DualAreaChart' && (
        <>
          <label>
            Equipo secundario (TX)
            <select
              value={selectedWidget.binding.secondaryDeviceId ?? ''}
              onChange={(e) =>
                onUpdateWidget(selectedWidget.id, {
                  binding: {
                    ...selectedWidget.binding,
                    secondaryDeviceId: e.target.value || null,
                  },
                })
              }
            >
              <option value="">— Mismo equipo —</option>
              {runtime.devices.map((d) => (
                <option key={d.id} value={d.id}>
                  {d.name}
                </option>
              ))}
            </select>
          </label>
          <label>
            Parámetro secundario (TX)
            <select
              value={selectedWidget.binding.secondaryParameterId ?? ''}
              onChange={(e) =>
                onUpdateWidget(selectedWidget.id, {
                  binding: {
                    ...selectedWidget.binding,
                    secondaryParameterId: e.target.value || null,
                  },
                })
              }
            >
              <option value="">Seleccionar variable TX…</option>
              {(
                runtime.parametersByDevice[
                  selectedWidget.binding.secondaryDeviceId ||
                    selectedWidget.binding.deviceId ||
                    ''
                ] ?? []
              ).map((p) => (
                <option key={p.id} value={p.id}>
                  {p.name} ({p.id})
                </option>
              ))}
            </select>
          </label>
        </>
      )}

      {selectedWidget.type === 'SwitchPortStrip' && (
        <>
          <div className="form-row">
            <label>
              Nº Puertos
              <input
                type="number"
                min={4}
                max={48}
                value={selectedWidget.binding.portCount ?? 16}
                onChange={(e) =>
                  onUpdateWidget(selectedWidget.id, {
                    binding: {
                      ...selectedWidget.binding,
                      portCount: Math.max(4, Math.min(48, Number(e.target.value) || 16)),
                    },
                  })
                }
              />
            </label>
            <label>
              Prefijo parámetro
              <input
                type="text"
                value={selectedWidget.binding.portPrefix ?? 'if_oper_status'}
                onChange={(e) =>
                  onUpdateWidget(selectedWidget.id, {
                    binding: {
                      ...selectedWidget.binding,
                      portPrefix: e.target.value || null,
                    },
                  })
                }
              />
            </label>
          </div>
          <label>
            Puertos críticos (ej. 1, 2, 24)
            <input
              type="text"
              value={(selectedWidget.binding.criticalPorts ?? []).join(', ')}
              onChange={(e) =>
                onUpdateWidget(selectedWidget.id, {
                  binding: {
                    ...selectedWidget.binding,
                    criticalPorts: e.target.value
                      .split(',')
                      .map((s) => Number(s.trim()))
                      .filter((n) => Number.isInteger(n) && n > 0),
                  },
                })
              }
            />
          </label>
        </>
      )}

      {selectedWidget.type === 'SignalPathMini' && (
        <div className="form-row">
          <label>
            Dirección puerto
            <select
              value={selectedWidget.binding.portDirection ?? 'Output'}
              onChange={(e) =>
                onUpdateWidget(selectedWidget.id, {
                  binding: {
                    ...selectedWidget.binding,
                    portDirection: e.target.value,
                  },
                })
              }
            >
              <option value="Output">Salida (OUT)</option>
              <option value="Input">Entrada (IN)</option>
            </select>
          </label>
          <label>
            Índice puerto (0-based)
            <input
              type="number"
              min={0}
              value={selectedWidget.binding.portIndex ?? 0}
              onChange={(e) =>
                onUpdateWidget(selectedWidget.id, {
                  binding: {
                    ...selectedWidget.binding,
                    portIndex: Math.max(0, Number(e.target.value) || 0),
                  },
                })
              }
            />
          </label>
        </div>
      )}

      {selectedWidget.type === 'ClockWidget' && (
        <>
          <label>
            Zona horaria
            <select
              value={selectedWidget.timezoneMode ?? 'Local'}
              onChange={(e) =>
                onUpdateWidget(selectedWidget.id, { timezoneMode: e.target.value })
              }
            >
              <option value="Local">Hora Local</option>
              <option value="Utc">UTC / ZULU</option>
            </select>
          </label>
          <div className="form-row">
            <label className="cp-grid-toggle">
              <input
                type="checkbox"
                checked={selectedWidget.showSeconds !== false}
                onChange={(e) =>
                  onUpdateWidget(selectedWidget.id, { showSeconds: e.target.checked })
                }
              />
              <span>Segundos</span>
            </label>
            <label className="cp-grid-toggle">
              <input
                type="checkbox"
                checked={Boolean(selectedWidget.showDate)}
                onChange={(e) =>
                  onUpdateWidget(selectedWidget.id, { showDate: e.target.checked })
                }
              />
              <span>Fecha</span>
            </label>
          </div>
        </>
      )}

      {(selectedWidget.type === 'GroupFrame' ||
        selectedWidget.type === 'SectionHeader') && (
        <>
          <label>
            Subtítulo / Nota
            <input
              type="text"
              value={selectedWidget.subtitle ?? ''}
              onChange={(e) =>
                onUpdateWidget(selectedWidget.id, { subtitle: e.target.value || null })
              }
            />
          </label>
          {selectedWidget.type === 'SectionHeader' && (
            <div className="form-row">
              <label>
                Tamaño
                <select
                  value={selectedWidget.textSize ?? 'lg'}
                  onChange={(e) =>
                    onUpdateWidget(selectedWidget.id, { textSize: e.target.value })
                  }
                >
                  <option value="sm">Pequeño</option>
                  <option value="md">Mediano</option>
                  <option value="lg">Grande</option>
                  <option value="xl">Extra</option>
                </select>
              </label>
              <label>
                Alineación
                <select
                  value={selectedWidget.textAlign ?? 'left'}
                  onChange={(e) =>
                    onUpdateWidget(selectedWidget.id, { textAlign: e.target.value })
                  }
                >
                  <option value="left">Izquierda</option>
                  <option value="center">Centro</option>
                  <option value="right">Derecha</option>
                </select>
              </label>
            </div>
          )}
        </>
      )}

      {selectedWidget.type === 'NavLinkButton' && (
        <>
          <label>
            Vista destino
            <select
              value={selectedWidget.binding.navTargetView ?? 'topology'}
              onChange={(e) =>
                onUpdateWidget(selectedWidget.id, {
                  binding: {
                    ...selectedWidget.binding,
                    navTargetView: e.target.value,
                  },
                })
              }
            >
              <option value="topology">Signal Flow Topology</option>
              <option value="operations">Operaciones (Equipo)</option>
              <option value="panels">Otro Panel Personalizado</option>
            </select>
          </label>
          {selectedWidget.binding.navTargetView === 'panels' && (
            <label>
              Panel destino
              <select
                value={selectedWidget.binding.navTargetPanelId ?? ''}
                onChange={(e) =>
                  onUpdateWidget(selectedWidget.id, {
                    binding: {
                      ...selectedWidget.binding,
                      navTargetPanelId: e.target.value || null,
                    },
                  })
                }
              >
                <option value="">Seleccionar panel…</option>
                {panels
                  .filter((p) => !p.isTemplate)
                  .map((p) => (
                    <option key={p.id} value={p.id}>
                      {p.name}
                    </option>
                  ))}
              </select>
            </label>
          )}
          {selectedWidget.binding.navTargetView === 'operations' && (
            <label>
              Equipo destino
              <select
                value={selectedWidget.binding.navTargetDeviceId ?? ''}
                onChange={(e) =>
                  onUpdateWidget(selectedWidget.id, {
                    binding: {
                      ...selectedWidget.binding,
                      navTargetDeviceId: e.target.value || null,
                    },
                  })
                }
              >
                <option value="">Seleccionar equipo…</option>
                {runtime.devices.map((d) => (
                  <option key={d.id} value={d.id}>
                    {d.name}
                  </option>
                ))}
              </select>
            </label>
          )}
        </>
      )}

      {selectedWidget.type === 'ActionButton' && (
        <>
          <label>
            Acción
            <select
              value={selectedWidget.binding.actionName ?? 'PollNow'}
              onChange={(e) =>
                onUpdateWidget(selectedWidget.id, {
                  binding: {
                    ...selectedWidget.binding,
                    actionName: e.target.value,
                  },
                })
              }
            >
              <option value="PollNow">Poll Ahora (SNMP/Telemetría)</option>
              <option value="ExecuteSalvo">Ejecutar Salvo</option>
              <option value="SetIntercomKey">Pulsar Tecla Intercom</option>
              <option value="Custom">Comando Personalizado</option>
            </select>
          </label>
          {selectedWidget.binding.actionName === 'ExecuteSalvo' && (
            <label>
              Salvo
              <select
                value={selectedWidget.binding.salvoId ?? ''}
                onChange={(e) =>
                  onUpdateWidget(selectedWidget.id, {
                    binding: {
                      ...selectedWidget.binding,
                      salvoId: e.target.value || null,
                    },
                  })
                }
              >
                <option value="">Seleccionar salvo…</option>
                {runtime.salvos.map((s) => (
                  <option key={s.id} value={s.id}>
                    {s.name}
                  </option>
                ))}
              </select>
            </label>
          )}
        </>
      )}

      {layoutMode === 'Grid' ? (
        <div className="form-row">
          <label>
            Ancho (1-12 col)
            <input
              type="number"
              min={1}
              max={12}
              value={selectedWidget.colSpan}
              onChange={(e) =>
                onUpdateWidget(selectedWidget.id, {
                  colSpan: Math.max(1, Math.min(12, Number(e.target.value) || 4)),
                })
              }
            />
          </label>
          <label>
            Alto (filas)
            <input
              type="number"
              min={1}
              max={4}
              value={selectedWidget.rowSpan}
              onChange={(e) =>
                onUpdateWidget(selectedWidget.id, {
                  rowSpan: Math.max(1, Math.min(4, Number(e.target.value) || 1)),
                })
              }
            />
          </label>
        </div>
      ) : (
        <div className="form-row">
          <label>
            Ancho (px)
            <input
              type="number"
              step={16}
              value={selectedWidget.width}
              onChange={(e) =>
                onUpdateWidget(selectedWidget.id, {
                  width: Math.max(160, Number(e.target.value) || 280),
                })
              }
            />
          </label>
          <label>
            Alto (px)
            <input
              type="number"
              step={16}
              value={selectedWidget.height}
              onChange={(e) =>
                onUpdateWidget(selectedWidget.id, {
                  height: Math.max(96, Number(e.target.value) || 180),
                })
              }
            />
          </label>
        </div>
      )}
    </aside>
  );
}
