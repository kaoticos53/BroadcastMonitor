import { useCallback, useEffect, useMemo, useRef, useState, type PointerEvent as ReactPointerEvent } from 'react';
import { apiClient } from '../../services/apiClient';
import type {
  AuthStatus,
  CustomPanelDefinition,
  CustomWidgetDefinition,
  CustomWidgetType,
  DeviceBlueprint,
  PanelLayoutMode,
  PanelScope,
} from '../../types/broadcast';
import {
  applyCanvasAlignment,
  computeSnapGuides,
  duplicateWidgets,
  snapToGrid,
  type CanvasAlignAction,
} from './canvasLayoutUtils';
import { DataTableEditorModal } from './DataTableEditorModal';
import { CustomWidgetRenderer, type WidgetRuntimeContext } from './WidgetRegistry';

interface CustomPanelsViewProps {
  runtime: WidgetRuntimeContext;
  authStatus: AuthStatus | null;
  focusDeviceId?: string | null;
}

const WIDGET_TYPES: { type: CustomWidgetType; label: string; defaultTitle: string }[] = [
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

export function CustomPanelsView({
  runtime,
  authStatus,
  focusDeviceId,
}: CustomPanelsViewProps) {
  const canEdit = !authStatus?.authEnabled || authStatus.role === 'Admin';
  const [panels, setPanels] = useState<CustomPanelDefinition[]>([]);
  const [activePanelId, setActivePanelId] = useState<string>('');
  const [editMode, setEditMode] = useState(false);
  const [selectedWidgetIds, setSelectedWidgetIds] = useState<string[]>([]);
  const selectedWidgetId = selectedWidgetIds[0] ?? null;
  const setSelectedWidgetId = useCallback((id: string | null) => {
    setSelectedWidgetIds(id ? [id] : []);
  }, []);
  const [historyPast, setHistoryPast] = useState<CustomPanelDefinition[]>([]);
  const [historyFuture, setHistoryFuture] = useState<CustomPanelDefinition[]>([]);
  const [showGrid, setShowGrid] = useState(true);
  const [snapGuides, setSnapGuides] = useState<{ vertical: number[]; horizontal: number[] }>({
    vertical: [],
    horizontal: [],
  });
  const [copiedWidgetStyle, setCopiedWidgetStyle] = useState<Partial<CustomWidgetDefinition> | null>(
    null,
  );
  const [tableEditorWidgetId, setTableEditorWidgetId] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [blueprints, setBlueprints] = useState<DeviceBlueprint[]>([]);
  const [pinnedPanelIds, setPinnedPanelIds] = useState<string[]>(() => {
    if (!focusDeviceId) return [];
    try {
      const raw = window.localStorage.getItem(`bm.ops.customPanels.${focusDeviceId}`);
      return raw ? (JSON.parse(raw) as string[]) : [];
    } catch {
      return [];
    }
  });
  const fileInputRef = useRef<HTMLInputElement | null>(null);

  useEffect(() => {
    if (!focusDeviceId) {
      setPinnedPanelIds([]);
      return;
    }
    try {
      const raw = window.localStorage.getItem(`bm.ops.customPanels.${focusDeviceId}`);
      setPinnedPanelIds(raw ? (JSON.parse(raw) as string[]) : []);
    } catch {
      setPinnedPanelIds([]);
    }
  }, [focusDeviceId]);

  const togglePinnedPanel = (panelId: string) => {
    setPinnedPanelIds((prev) => {
      const next = prev.includes(panelId)
        ? prev.filter((id) => id !== panelId)
        : [...prev, panelId];
      if (focusDeviceId) {
        try {
          window.localStorage.setItem(
            `bm.ops.customPanels.${focusDeviceId}`,
            JSON.stringify(next),
          );
        } catch {
          // ignore storage errors
        }
      }
      return next;
    });
  };

  const loadPanels = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const [list, cat] = await Promise.all([
        apiClient.getCustomPanels(),
        apiClient.getCatalog().catch(() => [] as DeviceBlueprint[]),
      ]);
      setPanels(list);
      setBlueprints(cat);
      setActivePanelId((prev) => {
        if (prev && list.some((p) => p.id === prev)) return prev;
        if (focusDeviceId) {
          const match = list.find((p) => !p.isTemplate && p.deviceId === focusDeviceId);
          if (match) return match.id;
        }
        return list[0]?.id ?? '';
      });
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setLoading(false);
    }
  }, [focusDeviceId]);

  useEffect(() => {
    void loadPanels();
  }, [loadPanels]);

  const templates = useMemo(() => panels.filter((p) => p.isTemplate), [panels]);

  const visiblePanels = useMemo(() => {
    if (!focusDeviceId) return panels;
    return panels
      .filter((p) => !p.isTemplate)
      .sort((a, b) => {
        const rank = (p: CustomPanelDefinition) =>
          p.deviceId === focusDeviceId ? 0 : p.scope === 'Global' || !p.deviceId ? 1 : 2;
        return rank(a) - rank(b);
      });
  }, [panels, focusDeviceId]);

  useEffect(() => {
    if (visiblePanels.length === 0) return;
    if (!visiblePanels.some((p) => p.id === activePanelId)) {
      const preferred = focusDeviceId
        ? visiblePanels.find((p) => p.deviceId === focusDeviceId) ?? visiblePanels[0]
        : visiblePanels[0];
      if (preferred) {
        setActivePanelId(preferred.id);
      }
    }
  }, [visiblePanels, activePanelId, focusDeviceId]);

  const activePanel = useMemo(
    () => visiblePanels.find((p) => p.id === activePanelId) ?? visiblePanels[0] ?? null,
    [visiblePanels, activePanelId],
  );

  const displayedPanels = useMemo(() => {
    if (!focusDeviceId) {
      return activePanel ? [activePanel] : [];
    }
    if (editMode) {
      return activePanel ? [activePanel] : [];
    }
    return visiblePanels.filter((p) => pinnedPanelIds.includes(p.id));
  }, [focusDeviceId, editMode, activePanel, visiblePanels, pinnedPanelIds]);

  const selectedWidget = useMemo(
    () => activePanel?.widgets.find((w) => w.id === selectedWidgetId) ?? null,
    [activePanel, selectedWidgetId],
  );

  const updateActivePanel = useCallback(
    (patch: Partial<CustomPanelDefinition>, options?: { skipHistory?: boolean }) => {
      if (!activePanel) return;
      if (!options?.skipHistory) {
        setHistoryPast((prev) => [...prev.slice(-39), structuredClone(activePanel)]);
        setHistoryFuture([]);
      }
      setPanels((prev) =>
        prev.map((p) => (p.id === activePanel.id ? { ...p, ...patch } : p)),
      );
    },
    [activePanel],
  );

  const updateWidget = useCallback(
    (
      widgetId: string,
      patch: Partial<CustomWidgetDefinition>,
      options?: { skipHistory?: boolean },
    ) => {
      if (!activePanel) return;
      updateActivePanel(
        {
          widgets: activePanel.widgets.map((w) => (w.id === widgetId ? { ...w, ...patch } : w)),
        },
        options,
      );
    },
    [activePanel, updateActivePanel],
  );

  const handleUndo = useCallback(() => {
    if (!activePanel || historyPast.length === 0) return;
    const prevSnapshot = historyPast[historyPast.length - 1];
    setHistoryPast((prev) => prev.slice(0, -1));
    setHistoryFuture((prev) => [structuredClone(activePanel), ...prev.slice(0, 39)]);
    setPanels((prev) =>
      prev.map((p) => (p.id === prevSnapshot.id ? prevSnapshot : p)),
    );
  }, [activePanel, historyPast]);

  const handleRedo = useCallback(() => {
    if (!activePanel || historyFuture.length === 0) return;
    const nextSnapshot = historyFuture[0];
    setHistoryFuture((prev) => prev.slice(1));
    setHistoryPast((prev) => [...prev.slice(-39), structuredClone(activePanel)]);
    setPanels((prev) =>
      prev.map((p) => (p.id === nextSnapshot.id ? nextSnapshot : p)),
    );
  }, [activePanel, historyFuture]);

  const handleDuplicateSelected = useCallback(() => {
    if (!activePanel || selectedWidgetIds.length === 0) return;
    const { nextWidgets, createdIds } = duplicateWidgets(activePanel.widgets, selectedWidgetIds);
    if (createdIds.length === 0) return;
    updateActivePanel({ widgets: nextWidgets });
    setSelectedWidgetIds(createdIds);
  }, [activePanel, selectedWidgetIds, updateActivePanel]);

  const handleSelectWidget = useCallback(
    (widgetId: string, additive: boolean) => {
      if (!editMode) return;
      if (!additive) {
        setSelectedWidgetIds([widgetId]);
        return;
      }
      setSelectedWidgetIds((prev) =>
        prev.includes(widgetId) ? prev.filter((id) => id !== widgetId) : [...prev, widgetId],
      );
    },
    [editMode],
  );

  const handleAlignSelected = useCallback(
    (action: CanvasAlignAction) => {
      if (!activePanel || selectedWidgetIds.length < 2) return;
      updateActivePanel({
        widgets: applyCanvasAlignment(activePanel.widgets, selectedWidgetIds, action),
      });
    },
    [activePanel, selectedWidgetIds, updateActivePanel],
  );

  useEffect(() => {
    setHistoryPast([]);
    setHistoryFuture([]);
    setSelectedWidgetIds([]);
  }, [activePanelId]);

  useEffect(() => {
    if (!editMode || !canEdit) return;
    const onKeyDown = (e: KeyboardEvent) => {
      const target = e.target as HTMLElement | null;
      const tag = target?.tagName?.toLowerCase();
      if (tag === 'input' || tag === 'textarea' || tag === 'select' || target?.isContentEditable) {
        return;
      }
      const mod = e.ctrlKey || e.metaKey;
      if (mod && e.key.toLowerCase() === 'z' && !e.shiftKey) {
        e.preventDefault();
        handleUndo();
      } else if (mod && (e.key.toLowerCase() === 'y' || (e.key.toLowerCase() === 'z' && e.shiftKey))) {
        e.preventDefault();
        handleRedo();
      } else if (mod && e.key.toLowerCase() === 'd') {
        e.preventDefault();
        handleDuplicateSelected();
      } else if ((e.key === 'Delete' || e.key === 'Backspace') && selectedWidgetIds.length > 0 && activePanel) {
        e.preventDefault();
        updateActivePanel({
          widgets: activePanel.widgets.filter((w) => !selectedWidgetIds.includes(w.id)),
        });
        setSelectedWidgetIds([]);
      }
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [
    editMode,
    canEdit,
    activePanel,
    selectedWidgetIds,
    handleUndo,
    handleRedo,
    handleDuplicateSelected,
    updateActivePanel,
  ]);

  const handleCreatePanel = async (scope: PanelScope, layoutMode: PanelLayoutMode) => {
    const id = `panel-${Date.now().toString(36)}`;
    const newPanel: CustomPanelDefinition = {
      id,
      name:
        scope === 'Global'
          ? 'Control General Multi-Equipo'
          : `Vista ${focusDeviceId || runtime.devices[0]?.name || 'Equipo'}`,
      scope,
      layoutMode,
      deviceId: scope === 'Device' ? focusDeviceId || runtime.devices[0]?.id || null : null,
      isTemplate: false,
      viewOrder: panels.length,
      widgets: [],
    };
    const saved = await apiClient.saveCustomPanel(id, newPanel);
    setPanels((prev) => [...prev, saved]);
    setActivePanelId(saved.id);
    setEditMode(true);
    setSelectedWidgetId(null);
  };

  const handleSaveCurrent = async () => {
    if (!activePanel) return;
    setSaving(true);
    setError(null);
    setNotice(null);
    try {
      const saved = await apiClient.saveCustomPanel(activePanel.id, activePanel);
      setPanels((prev) => prev.map((p) => (p.id === saved.id ? saved : p)));
      setNotice(`Panel '${saved.name}' guardado.`);
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setSaving(false);
    }
  };

  const handleSaveAsTemplate = async () => {
    if (!activePanel) return;
    const tplId = `tpl-${Date.now().toString(36)}`;
    const tpl: CustomPanelDefinition = {
      ...activePanel,
      id: tplId,
      name: `${activePanel.name} (Plantilla)`,
      isTemplate: true,
      deviceId: null,
    };
    const saved = await apiClient.saveCustomPanel(tplId, tpl);
    setPanels((prev) => [...prev, saved]);
    setNotice(`Plantilla '${saved.name}' creada.`);
  };

  const handleInstantiateTemplate = async (templateId: string) => {
    const targetDev = focusDeviceId || runtime.devices[0]?.id;
    const created = await apiClient.instantiateCustomPanel(templateId, {
      deviceId: targetDev,
    });
    setPanels((prev) => [...prev, created]);
    setActivePanelId(created.id);
    setNotice(`Panel creado desde plantilla.`);
  };

  const handleDeletePanel = async () => {
    if (!activePanel) return;
    if (!window.confirm(`¿Eliminar el panel '${activePanel.name}'?`)) return;
    await apiClient.deleteCustomPanel(activePanel.id);
    const remaining = panels.filter((p) => p.id !== activePanel.id);
    setPanels(remaining);
    setActivePanelId(remaining[0]?.id ?? '');
  };

  const effectiveRuntime: WidgetRuntimeContext = useMemo(
    () => ({
      ...runtime,
      onNavigate: (target) => {
        if (target.panelId && panels.some((p) => p.id === target.panelId)) {
          setActivePanelId(target.panelId);
          setSelectedWidgetId(null);
        }
        runtime.onNavigate?.(target);
      },
    }),
    [runtime, panels, setSelectedWidgetId],
  );

  const handleAddWidget = (type: CustomWidgetType, title: string) => {
    if (!activePanel) return;
    const count = activePanel.widgets.length;
    const routerFallback =
      type === 'RouterMini'
        ? runtime.devices.find((d) => d.capabilities.includes('RouterControl'))?.id
        : undefined;
    const defaultDevice =
      activePanel.deviceId || focusDeviceId || routerFallback || runtime.devices[0]?.id || '';
    const isWide =
      type === 'RouterMini' || type === 'GroupFrame' || type === 'SectionHeader';
    const isMedium =
      type === 'DataTable' ||
      type === 'TimeseriesChart' ||
      type === 'DualAreaChart' ||
      type === 'PowerSummary' ||
      type === 'SwitchPortStrip' ||
      type === 'SignalPathMini';
    const newWidget: CustomWidgetDefinition = {
      id: `w-${Date.now().toString(36)}-${count}`,
      type,
      title,
      binding: {
        deviceId: defaultDevice || null,
        parameterId: runtime.parametersByDevice[defaultDevice]?.[0]?.id ?? null,
        portCount: type === 'SwitchPortStrip' ? 16 : null,
        portPrefix: type === 'SwitchPortStrip' ? 'if_oper_status' : null,
        portDirection: type === 'SignalPathMini' ? 'Output' : null,
        portIndex: type === 'SignalPathMini' ? 0 : null,
        navTargetView: type === 'NavLinkButton' ? 'topology' : null,
      },
      colSpan: isWide ? 12 : isMedium ? 6 : 4,
      rowSpan: type === 'RouterMini' || type === 'GroupFrame' ? 2 : 1,
      x: 16 + (count % 3) * 320,
      y: 16 + Math.floor(count / 3) * 208,
      width:
        type === 'RouterMini' || type === 'GroupFrame'
          ? 640
          : type === 'SwitchPortStrip' || type === 'SignalPathMini'
            ? 480
            : type === 'DualAreaChart' || type === 'PowerSummary'
              ? 384
              : 304,
      height:
        type === 'RouterMini'
          ? 384
          : type === 'GroupFrame'
            ? 320
            : type === 'SectionHeader'
              ? 96
              : type === 'DualAreaChart' || type === 'PowerSummary'
                ? 224
                : 192,
      timezoneMode: type === 'ClockWidget' ? 'Local' : null,
      showSeconds: type === 'ClockWidget' ? true : null,
      textSize: type === 'SectionHeader' ? 'lg' : null,
      textAlign: type === 'SectionHeader' ? 'left' : null,
    };
    updateActivePanel({ widgets: [...activePanel.widgets, newWidget] });
    setSelectedWidgetId(newWidget.id);
  };

  const startCanvasDrag = (
    e: ReactPointerEvent<HTMLElement>,
    widget: CustomWidgetDefinition,
    mode: 'move' | 'resize',
  ) => {
    if (!editMode || activePanel?.layoutMode !== 'Canvas') return;
    e.stopPropagation();
    e.preventDefault();
    const startX = e.clientX;
    const startY = e.clientY;
    const origX = widget.x;
    const origY = widget.y;
    const origW = widget.width;
    const origH = widget.height;
    const movingIds = selectedWidgetIds.includes(widget.id) ? selectedWidgetIds : [widget.id];
    const origPositions = new Map(
      activePanel.widgets
        .filter((w) => movingIds.includes(w.id))
        .map((w) => [w.id, { x: w.x, y: w.y }]),
    );

    setHistoryPast((prev) => [...prev.slice(-39), structuredClone(activePanel)]);
    setHistoryFuture([]);

    const onMove = (ev: PointerEvent) => {
      const dx = ev.clientX - startX;
      const dy = ev.clientY - startY;
      if (mode === 'move') {
        const guides = computeSnapGuides(
          { id: widget.id, x: origX + dx, y: origY + dy, width: widget.width, height: widget.height },
          activePanel.widgets.filter((w) => !movingIds.includes(w.id)),
        );
        setSnapGuides({ vertical: guides.vertical, horizontal: guides.horizontal });
        const deltaX = guides.snappedX - origX;
        const deltaY = guides.snappedY - origY;
        updateActivePanel(
          {
            widgets: activePanel.widgets.map((w) => {
              const base = origPositions.get(w.id);
              if (!base) return w;
              return {
                ...w,
                x: Math.max(0, base.x + deltaX),
                y: Math.max(0, base.y + deltaY),
              };
            }),
          },
          { skipHistory: true },
        );
      } else {
        updateWidget(
          widget.id,
          {
            width: Math.max(160, snapToGrid(origW + dx)),
            height: Math.max(96, snapToGrid(origH + dy)),
          },
          { skipHistory: true },
        );
      }
    };

    const onUp = () => {
      setSnapGuides({ vertical: [], horizontal: [] });
      window.removeEventListener('pointermove', onMove);
      window.removeEventListener('pointerup', onUp);
    };

    window.addEventListener('pointermove', onMove);
    window.addEventListener('pointerup', onUp);
  };

  const handleExportJson = () => {
    if (!activePanel) return;
    const blob = new Blob([JSON.stringify(activePanel, null, 2)], {
      type: 'application/json;charset=utf-8',
    });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = `${activePanel.id}.json`;
    a.click();
    URL.revokeObjectURL(url);
  };

  const handleImportJson = async (file?: File) => {
    if (!file) return;
    try {
      const parsed = JSON.parse(await file.text()) as CustomPanelDefinition;
      const id = parsed.id || `panel-${Date.now().toString(36)}`;
      const saved = await apiClient.saveCustomPanel(id, { ...parsed, id });
      setPanels((prev) => [...prev.filter((p) => p.id !== saved.id), saved]);
      setActivePanelId(saved.id);
      setNotice(`Panel '${saved.name}' importado.`);
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    }
  };

  const inspectorDeviceParams =
    (selectedWidget?.binding.deviceId
      ? runtime.parametersByDevice[selectedWidget.binding.deviceId]
      : []) ?? [];

  return (
    <section className="panel custom-panels-shell" aria-label="Custom Panels Studio">
      <div className="panel-header cp-header">
        <div>
          <h2>{focusDeviceId ? `Vistas Personalizadas` : 'Paneles y Formularios Personalizados'}</h2>
          <p className="panel-subtitle">
            Editor híbrido Grid 12-Col + Canvas Libre (snap 16px) con variables SNMP y multi-equipo.
          </p>
        </div>

        <div className="cp-toolbar">
          {canEdit && (
            <>
              <button
                type="button"
                className="btn btn-primary btn-sm"
                onClick={() => void handleCreatePanel(focusDeviceId ? 'Device' : 'Global', 'Grid')}
              >
                + Nuevo Panel
              </button>
              {templates.length > 0 && (
                <select
                  aria-label="Crear desde plantilla"
                  value=""
                  onChange={(e) => {
                    if (e.target.value) void handleInstantiateTemplate(e.target.value);
                  }}
                >
                  <option value="">+ Desde plantilla…</option>
                  {templates.map((t) => (
                    <option key={t.id} value={t.id}>
                      {t.name}
                    </option>
                  ))}
                </select>
              )}
              {activePanel && (
                <>
                  <button
                    type="button"
                    className={`btn btn-sm ${editMode ? 'btn-primary' : 'btn-secondary'}`}
                    onClick={() => setEditMode((prev) => !prev)}
                  >
                    {editMode ? 'Modo: Edición' : 'Editar Panel'}
                  </button>
                  <button
                    type="button"
                    className="btn btn-secondary btn-sm"
                    disabled={saving}
                    onClick={() => void handleSaveCurrent()}
                  >
                    {saving ? 'Guardando…' : 'Guardar'}
                  </button>
                  <button
                    type="button"
                    className="btn btn-secondary btn-sm"
                    onClick={() => void handleSaveAsTemplate()}
                  >
                    Guardar Plantilla
                  </button>
                  <button
                    type="button"
                    className="btn btn-secondary btn-sm"
                    onClick={handleExportJson}
                  >
                    Exportar
                  </button>
                  <button
                    type="button"
                    className="btn btn-secondary btn-sm"
                    onClick={() => fileInputRef.current?.click()}
                  >
                    Importar
                  </button>
                  <input
                    ref={fileInputRef}
                    type="file"
                    accept="application/json"
                    hidden
                    onChange={(e) => void handleImportJson(e.target.files?.[0])}
                  />
                  <button
                    type="button"
                    className="btn btn-secondary btn-sm"
                    onClick={() => void handleDeletePanel()}
                  >
                    Eliminar
                  </button>
                </>
              )}
            </>
          )}
        </div>
      </div>

      {error && <p className="inline-error">{error}</p>}
      {notice && <p className="inline-notice">{notice}</p>}

      {/* Panel view tabs */}
      <div className="cp-tabs-bar">
        {visiblePanels.map((p) => {
          const isPinned = focusDeviceId ? pinnedPanelIds.includes(p.id) : false;
          return (
            <div
              key={p.id}
              className={`cp-tab-chip ${p.id === activePanel?.id ? 'is-active' : ''}`}
            >
              {focusDeviceId && (
                <label className="cp-pin-toggle" title="Marcar para mostrar simultáneamente en Operaciones">
                  <input
                    type="checkbox"
                    aria-label={`Mostrar ${p.name} en Operaciones`}
                    checked={isPinned}
                    onChange={() => togglePinnedPanel(p.id)}
                  />
                </label>
              )}
              <button
                type="button"
                className={`cp-tab-btn ${p.id === activePanel?.id ? 'is-active' : ''}`}
                onClick={() => {
                  setActivePanelId(p.id);
                  setSelectedWidgetId(null);
                }}
              >
                <span>{p.name}</span>
                {p.isTemplate && <span className="badge badge-info">TPL</span>}
                {focusDeviceId && (p.scope === 'Global' || !p.deviceId) && (
                  <span className="badge badge-info">Global</span>
                )}
                <span className="mono muted-xs">{p.layoutMode}</span>
              </button>
            </div>
          );
        })}
        {loading && <span className="muted-xs">Cargando paneles…</span>}
      </div>

      {!activePanel ? (
        <div className="empty-state">
          No hay paneles personalizados aún. Pulsa <strong>+ Nuevo Panel</strong> para diseñar uno.
        </div>
      ) : (
        <>
          {editMode && canEdit && (
            <div className="cp-edit-bar">
              <div className="cp-edit-meta">
                <input
                  type="text"
                  value={activePanel.name}
                  aria-label="Nombre del panel"
                  onChange={(e) => updateActivePanel({ name: e.target.value })}
                />
                <select
                  aria-label="Modo de layout"
                  value={activePanel.layoutMode}
                  onChange={(e) =>
                    updateActivePanel({ layoutMode: e.target.value as PanelLayoutMode })
                  }
                >
                  <option value="Grid">Layout: Grid 12-Col</option>
                  <option value="Canvas">Layout: Canvas Libre (16px)</option>
                </select>
                <select
                  aria-label="Ámbito del panel"
                  value={activePanel.scope}
                  onChange={(e) =>
                    updateActivePanel({ scope: e.target.value as PanelScope })
                  }
                >
                  <option value="Device">Por Equipo</option>
                  <option value="Global">Global Multi-Equipo</option>
                </select>
                <select
                  aria-label="Plantilla de equipo asociada"
                  value={activePanel.blueprintId ?? ''}
                  onChange={(e) =>
                    updateActivePanel({ blueprintId: e.target.value || null })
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
                    onClick={() => handleAddWidget(wt.type, wt.defaultTitle)}
                  >
                    {wt.label}
                  </button>
                ))}
                <span className="cp-toolbar-sep" />
                <button
                  type="button"
                  className="btn btn-secondary btn-xs"
                  disabled={historyPast.length === 0}
                  onClick={handleUndo}
                  title="Deshacer (Ctrl+Z)"
                >
                  ↶ Deshacer
                </button>
                <button
                  type="button"
                  className="btn btn-secondary btn-xs"
                  disabled={historyFuture.length === 0}
                  onClick={handleRedo}
                  title="Rehacer (Ctrl+Y)"
                >
                  ↷ Rehacer
                </button>
                <button
                  type="button"
                  className="btn btn-secondary btn-xs"
                  disabled={selectedWidgetIds.length === 0}
                  onClick={handleDuplicateSelected}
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
                        onChange={(e) => setShowGrid(e.target.checked)}
                      />
                      <span>Rejilla 16px</span>
                    </label>
                    {selectedWidgetIds.length >= 2 && (
                      <div className="cp-align-group" role="group" aria-label="Alineación Canvas">
                        <button type="button" className="btn btn-secondary btn-xs" onClick={() => handleAlignSelected('left')} title="Alinear izquierda">
                          ◧ Izq
                        </button>
                        <button type="button" className="btn btn-secondary btn-xs" onClick={() => handleAlignSelected('right')} title="Alinear derecha">
                          ◨ Der
                        </button>
                        <button type="button" className="btn btn-secondary btn-xs" onClick={() => handleAlignSelected('top')} title="Alinear arriba">
                          ⬒ Arriba
                        </button>
                        <button type="button" className="btn btn-secondary btn-xs" onClick={() => handleAlignSelected('bottom')} title="Alinear abajo">
                          ⬓ Abajo
                        </button>
                        <button type="button" className="btn btn-secondary btn-xs" onClick={() => handleAlignSelected('matchWidth')} title="Igualar ancho">
                          ↔ Ancho
                        </button>
                        <button type="button" className="btn btn-secondary btn-xs" onClick={() => handleAlignSelected('matchHeight')} title="Igualar alto">
                          ↕ Alto
                        </button>
                        {selectedWidgetIds.length >= 3 && (
                          <>
                            <button type="button" className="btn btn-secondary btn-xs" onClick={() => handleAlignSelected('distributeH')} title="Distribuir horizontalmente">
                              ⋯ Dist H
                            </button>
                            <button type="button" className="btn btn-secondary btn-xs" onClick={() => handleAlignSelected('distributeV')} title="Distribuir verticalmente">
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
          )}

          <div className={`cp-workspace ${editMode && selectedWidget ? 'has-inspector' : ''}`}>
            <div className="cp-multi-stack">
              {displayedPanels.length === 0 ? (
                <div className="empty-state">
                  No hay ninguna vista seleccionada. Marca la casilla de uno o más paneles arriba para mostrarlos aquí.
                </div>
              ) : (
                displayedPanels.map((panelItem) => {
                const isEditingThis = editMode && panelItem.id === activePanel.id;
                return (
                  <div key={panelItem.id} className="cp-panel-instance">
                    {displayedPanels.length > 1 && (
                      <div className="cp-instance-header">
                        <strong>{panelItem.name}</strong>
                        <span className="mono muted-xs">{panelItem.layoutMode}</span>
                      </div>
                    )}
                    {panelItem.layoutMode === 'Grid' ? (
                      <div className="cp-grid-surface">
                        {panelItem.widgets.map((w) => (
                          <div
                            key={w.id}
                            className={`cp-widget-card ${isEditingThis && selectedWidgetIds.includes(w.id) ? 'is-selected' : ''}`}
                            style={{
                              gridColumn: `span ${Math.max(1, Math.min(12, w.colSpan))}`,
                              minHeight: `${Math.max(140, w.rowSpan * 160)}px`,
                            }}
                            onClick={(e) =>
                              isEditingThis && handleSelectWidget(w.id, e.shiftKey || e.ctrlKey || e.metaKey)
                            }
                          >
                            <div className="cp-widget-header">
                              <strong>{w.title}</strong>
                              {isEditingThis && (
                                <button
                                  type="button"
                                  className="bc-tree-action-btn bc-tree-action-danger"
                                  onClick={(e) => {
                                    e.stopPropagation();
                                    updateActivePanel({
                                      widgets: activePanel.widgets.filter((x) => x.id !== w.id),
                                    });
                                    if (selectedWidgetId === w.id) setSelectedWidgetId(null);
                                  }}
                                >
                                  ✕
                                </button>
                              )}
                            </div>
                            <div className="cp-widget-body">
                              <CustomWidgetRenderer widget={w} ctx={effectiveRuntime} />
                            </div>
                          </div>
                        ))}
                      </div>
                    ) : (
                      <div
                        className={`cp-canvas-surface ${isEditingThis && showGrid ? 'has-grid' : ''}`}
                      >
                        {isEditingThis &&
                          snapGuides.vertical.map((xPos) => (
                            <div
                              key={`vg-${xPos}`}
                              className="cp-snap-guide-v"
                              style={{ left: `${xPos}px` }}
                            />
                          ))}
                        {isEditingThis &&
                          snapGuides.horizontal.map((yPos) => (
                            <div
                              key={`hg-${yPos}`}
                              className="cp-snap-guide-h"
                              style={{ top: `${yPos}px` }}
                            />
                          ))}
                        {panelItem.widgets.map((w) => (
                          <div
                            key={w.id}
                            className={`cp-widget-card cp-canvas-widget ${w.type === 'GroupFrame' ? 'is-group-frame' : ''} ${isEditingThis && selectedWidgetIds.includes(w.id) ? 'is-selected' : ''}`}
                            style={{
                              left: `${w.x}px`,
                              top: `${w.y}px`,
                              width: `${w.width}px`,
                              height: `${w.height}px`,
                            }}
                            onClick={(e) =>
                              isEditingThis && handleSelectWidget(w.id, e.shiftKey || e.ctrlKey || e.metaKey)
                            }
                          >
                            <div
                              className={`cp-widget-header ${isEditingThis ? 'is-draggable' : ''}`}
                              onPointerDown={(e) => isEditingThis && startCanvasDrag(e, w, 'move')}
                            >
                              <strong>{w.title}</strong>
                              {isEditingThis && (
                                <button
                                  type="button"
                                  className="bc-tree-action-btn bc-tree-action-danger"
                                  onClick={(e) => {
                                    e.stopPropagation();
                                    updateActivePanel({
                                      widgets: activePanel.widgets.filter((x) => x.id !== w.id),
                                    });
                                    if (selectedWidgetId === w.id) setSelectedWidgetId(null);
                                  }}
                                >
                                  ✕
                                </button>
                              )}
                            </div>
                            <div className="cp-widget-body">
                              <CustomWidgetRenderer widget={w} ctx={effectiveRuntime} />
                            </div>
                            {isEditingThis && (
                              <div
                                className="cp-resize-handle"
                                onPointerDown={(e) => startCanvasDrag(e, w, 'resize')}
                                title="Arrastra para redimensionar"
                              />
                            )}
                          </div>
                        ))}
                      </div>
                    )}
                  </div>
                );
                })
              )}
            </div>

            {editMode && selectedWidget && (
              <aside className="cp-widget-inspector" aria-label="Propiedades del Widget">
                <div className="cp-rules-header">
                  <h3>
                    Widget: {selectedWidget.title}
                    {selectedWidgetIds.length > 1 ? ` (+${selectedWidgetIds.length - 1})` : ''}
                  </h3>
                  <div className="cp-cell-copy-actions">
                    <button
                      type="button"
                      className="btn btn-secondary btn-xs"
                      title="Copiar color, unidad y umbrales"
                      onClick={() =>
                        setCopiedWidgetStyle({
                          color: selectedWidget.color,
                          unit: selectedWidget.unit,
                          minValue: selectedWidget.minValue,
                          maxValue: selectedWidget.maxValue,
                          warningThreshold: selectedWidget.warningThreshold,
                          criticalThreshold: selectedWidget.criticalThreshold,
                        })
                      }
                    >
                      Copiar estilo
                    </button>
                    <button
                      type="button"
                      className="btn btn-secondary btn-xs"
                      disabled={!copiedWidgetStyle}
                      title="Pegar estilo y umbrales en el widget seleccionado"
                      onClick={() => {
                        if (!copiedWidgetStyle) return;
                        updateWidget(selectedWidget.id, copiedWidgetStyle);
                      }}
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
                    onChange={(e) => updateWidget(selectedWidget.id, { title: e.target.value })}
                  />
                </label>
                <label>
                  Equipo origen
                  <select
                    value={selectedWidget.binding.deviceId ?? ''}
                    onChange={(e) =>
                      updateWidget(selectedWidget.id, {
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
                          updateWidget(selectedWidget.id, {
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
                            updateWidget(selectedWidget.id, {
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
                            updateWidget(selectedWidget.id, {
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
                            updateWidget(selectedWidget.id, {
                              tableColumns: null,
                              tableRows: null,
                            });
                          } else {
                            setTableEditorWidgetId(selectedWidget.id);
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
                        onClick={() => setTableEditorWidgetId(selectedWidget.id)}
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
                            updateWidget(selectedWidget.id, {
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
                          updateWidget(selectedWidget.id, {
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
                          updateWidget(selectedWidget.id, {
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
                            updateWidget(selectedWidget.id, {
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
                            updateWidget(selectedWidget.id, {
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
                          updateWidget(selectedWidget.id, {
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
                          updateWidget(selectedWidget.id, {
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
                          updateWidget(selectedWidget.id, {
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
                          updateWidget(selectedWidget.id, { timezoneMode: e.target.value })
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
                            updateWidget(selectedWidget.id, { showSeconds: e.target.checked })
                          }
                        />
                        <span>Segundos</span>
                      </label>
                      <label className="cp-grid-toggle">
                        <input
                          type="checkbox"
                          checked={Boolean(selectedWidget.showDate)}
                          onChange={(e) =>
                            updateWidget(selectedWidget.id, { showDate: e.target.checked })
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
                          updateWidget(selectedWidget.id, { subtitle: e.target.value || null })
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
                              updateWidget(selectedWidget.id, { textSize: e.target.value })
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
                              updateWidget(selectedWidget.id, { textAlign: e.target.value })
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
                          updateWidget(selectedWidget.id, {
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
                            updateWidget(selectedWidget.id, {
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
                            updateWidget(selectedWidget.id, {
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
                          updateWidget(selectedWidget.id, {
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
                            updateWidget(selectedWidget.id, {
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

                {activePanel.layoutMode === 'Grid' ? (
                  <div className="form-row">
                    <label>
                      Ancho (1-12 col)
                      <input
                        type="number"
                        min={1}
                        max={12}
                        value={selectedWidget.colSpan}
                        onChange={(e) =>
                          updateWidget(selectedWidget.id, {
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
                          updateWidget(selectedWidget.id, {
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
                          updateWidget(selectedWidget.id, {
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
                          updateWidget(selectedWidget.id, {
                            height: Math.max(96, Number(e.target.value) || 180),
                          })
                        }
                      />
                    </label>
                  </div>
                )}
              </aside>
            )}
          </div>
        </>
      )}
      {tableEditorWidgetId &&
        activePanel &&
        (() => {
          const targetWidget = activePanel.widgets.find((w) => w.id === tableEditorWidgetId);
          if (!targetWidget) return null;
          return (
            <DataTableEditorModal
              title={targetWidget.title}
              initialColumns={targetWidget.tableColumns ?? []}
              initialRows={targetWidget.tableRows ?? []}
              defaultDeviceId={targetWidget.binding.deviceId}
              ctx={runtime}
              onSave={(columns, rows) =>
                updateWidget(targetWidget.id, { tableColumns: columns, tableRows: rows })
              }
              onClose={() => setTableEditorWidgetId(null)}
            />
          );
        })()}
    </section>
  );
}
