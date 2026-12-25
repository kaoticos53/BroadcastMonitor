# CURRENT_STATE.md

- **Última actualización**: 2026-12-25
- **Base en Git**: commit `c420253` (`master`, reorganización Pasos 1–4 commiteada) + catálogo `web/src/widgets/` sin commitear.

## Completado
- **Catálogo de Widgets Reutilizables (`web/src/widgets/`, ADR-53)**:
  - Spec: `.ai/specs/widgets-plugin-catalog.md`.
  - Contrato y registro: `web/src/widgets/registry/{types.ts,widgetRegistry.ts,CustomWidgetRenderer.tsx}` + barrel `web/src/widgets/index.ts`.
  - 15 widgets extraídos como módulos `WidgetPlugin` autocontenidos en 5 categorías:
    - `telemetry/`: `ParameterThresholdFields`, `KpiGaugeWidget`, `TimeseriesChartWidget`, `DualAreaChartWidget`, `data-table/{evaluateTableCell,DataTableWidget,DataTableEditorModal}`.
    - `control/`: `ActionButtonWidget`, `RouterMiniWidget` (adaptador fino de `components/routing/RouterMatrixPanel`).
    - `status/`: `AlarmLedWidget`, `HealthHeartbeatWidget`, `SignalPathMiniWidget`.
    - `infrastructure/`: `PowerSummaryWidget`, `SwitchPortStripWidget`.
    - `layout/`: `GroupFrameWidget`, `SectionHeaderWidget`, `ClockWidget`, `NavLinkButtonWidget`.
  - Editor desacoplado en `web/src/components/panels/` (`PanelEditToolbar` agrupado por categorías desde `getWidgetsByCategory()`, `CustomPanelsView` usando `createWidgetFromPlugin()`, `WidgetInspector` delegando en `plugin.Inspector`).
  - Eliminados `WidgetRegistry.tsx`, `DataTableEditorModal.tsx` y `components/panels/widgets/InfraAndMcrWidgets.tsx`.
  - Tests: nuevo `web/src/widgets/registry/widgetRegistry.test.tsx` + `web/src/widgets/__tests__/InfraAndMcrWidgets.test.tsx` reubicado.
  - CSS: grupos `.cp-palette-group` / `.cp-palette-group-label` en `web/src/styles/custom-panels.css`.

## Siguiente paso
- Commit del catálogo `web/src/widgets/` cuando el usuario lo indique.

## Verificación reciente
- `npm run build --prefix web`: `tsc -b && vite build` salida 0 (`785 modules transformed`, `index-D_B5eOsp.css`: `85.40 kB`).
- `npm test --prefix web`: 27/27 archivos, 81/81 tests superados (salida 0).
- `dotnet build BroadcastMonitor.sln`: 0 advertencias, 0 errores (salida 0).
- `dotnet test BroadcastMonitor.sln --no-build`: 298/299 en primera pasada (flaky timing conocido `SimulatedSwitcherDriver_SatisfiesIsp_AndExecutesPreviewProgramCut`), superado en reejecución aislada (`1/1`, `201 ms`, salida 0).
