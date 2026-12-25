# CURRENT_STATE.md

- **Última actualización**: 2026-12-25
- **Base en Git**: commit `22c31a3` (`master`, Pasos 1 y 2 commiteados) + Paso 3 sin commitear.

## Completado recientemente
- **Paso 1 (`7aacda2`)**: `MonitoringEndpoints.cs` → 7 módulos `*Endpoints.cs` en `src/Broadcast.Api/Endpoints/`.
- **Paso 2 (`22c31a3`)**: `styles.css` → 9 módulos en `web/src/styles/`; `types/broadcast.ts` → 6 módulos acíclicos + barrel; `services/apiClient.ts` → `httpClient.ts` + 6 `*Api.ts`.
- **Paso 3 — Descomposición de monolitos React (en working tree)**:
  - `CustomPanelsView.tsx` (`1.593 → 894` líneas) + `PanelEditToolbar.tsx` (`190`) + `WidgetInspector.tsx` (`618`).
  - `App.tsx` (`1.507 → 461` líneas) + `hooks/useMonitoringState.ts` (`896`) + `OperationsWorkspaceView.tsx` (`471`).
  - `TopologyView.tsx` (`3.845 → 3.044` líneas) + `topology/topologyNodeBuilders.tsx` (`467`) + `topology/TopologyToolbar.tsx` (`436`) + `topology/TopologyOverlays.tsx` (`243`).
  - Spec cerrada: `.ai/specs/refactor-react-monoliths.md`.

## Siguiente paso
- Commit del Paso 3 (si el usuario lo solicita) y **Paso 4**: reubicar archivos sueltos en `features/` y subcarpetas de `Broadcast.Core` / `Broadcast.Contracts` / `Broadcast.Infrastructure/Persistence`.

## Verificación reciente
- `npm run build --prefix web`: `tsc -b && vite build` salida 0 (`767 modules transformed`, `index-DFWb7sN_.css`: `85.07 kB`).
- `npm test --prefix web`: 26/26 archivos, 77/77 tests superados (salida 0).
