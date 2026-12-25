# Sesión 2026-12-25 — Catálogo de Widgets `web/src/widgets/`

## Objetivo
Promover los 15 widgets de Paneles Personalizados a un catálogo reutilizable y autocontenido en `web/src/widgets/` siguiendo el patrón *Widget Plugin*, desacoplando `components/panels/`.

## Cambios clave
- Spec creada: `.ai/specs/widgets-plugin-catalog.md`.
- Contrato y registro: `web/src/widgets/registry/{types.ts,widgetRegistry.ts,CustomWidgetRenderer.tsx}` y barrel `web/src/widgets/index.ts`.
- 15 plugins extraídos en `web/src/widgets/{telemetry,control,status,infrastructure,layout}/`, moviendo `DataTableEditorModal.tsx` y `evaluateTableCell.ts` a `telemetry/data-table/`.
- `PanelEditToolbar.tsx` ahora renderiza la paleta agrupada por categoría desde `getWidgetsByCategory()`.
- `CustomPanelsView.tsx` reemplaza la lógica hardcodeada de `handleAddWidget` por `createWidgetFromPlugin()`.
- `WidgetInspector.tsx` conserva solo cabecera/campos comunes/dimensiones y delega en `WIDGET_REGISTRY[type]?.Inspector`.
- Estilos de grupos de paleta añadidos a `web/src/styles/custom-panels.css`.
- Eliminados `WidgetRegistry.tsx`, `DataTableEditorModal.tsx` y `components/panels/widgets/InfraAndMcrWidgets.tsx`.
- Nuevo test `web/src/widgets/registry/widgetRegistry.test.tsx` y `InfraAndMcrWidgets.test.tsx` reubicado en `web/src/widgets/__tests__/`.

## Decisiones
- Se mantiene `registry/types.ts` separado de `registry/widgetRegistry.ts` para evitar importaciones circulares.
- Las superficies completas en `components/{routing,devices,operations,studio}/` permanecen en su sitio; `RouterMiniWidget` actúa como adaptador fino sobre `RouterMatrixPanel`.
- Sin cambios en backend `.NET` ni contratos JSON/API.
- No se realizó `git commit` (pendiente de indicación del usuario).

## Verificación
- `npm run build --prefix web`: salida 0 (`785 modules transformed`).
- `npm test --prefix web`: 27/27 archivos, 81/81 tests superados (salida 0).
- `dotnet build BroadcastMonitor.sln`: 0 advertencias, 0 errores.
- `dotnet test BroadcastMonitor.sln --no-build`: 298/299 (fallo transitorio conocido en `SimulatedSwitcherDriver_SatisfiesIsp_AndExecutesPreviewProgramCut`); reejecución aislada `1/1` en `201 ms` (salida 0).

## Siguiente paso
- Revisión del usuario y commit si procede.
