# Sesión 2026-12-25 — Descomposición de monolitos React (Paso 3)

## Objetivo
- Commitear el Paso 2 (`styles/`, `types/`, `services/api/`) y descomponer `CustomPanelsView.tsx`, `App.tsx` y `TopologyView.tsx` sin alterar funcionalidad, props públicas ni tests.

## Cambios clave
- Commit Paso 2: `22c31a3` (`refactor(web): modularize styles, TypeScript types, and apiClient by domain`).
- `web/src/components/panels/`:
  - `CustomPanelsView.tsx`: `1.593 → 894` líneas.
  - Extraídos `PanelEditToolbar.tsx` (`190`) y `WidgetInspector.tsx` (`618`).
- `web/src/`:
  - `App.tsx`: `1.507 → 461` líneas.
  - Extraídos `hooks/useMonitoringState.ts` (`896`) y `components/OperationsWorkspaceView.tsx` (`471`).
- `web/src/components/topology/`:
  - `TopologyView.tsx`: `3.845 → 3.044` líneas (conservando `export { buildDevicePorts, formatPortConnectorPill }`).
  - Extraídos `topologyNodeBuilders.tsx` (`467`), `TopologyToolbar.tsx` (`436`) y `TopologyOverlays.tsx` (`243`).
- Spec SDD: `.ai/specs/refactor-react-monoliths.md` (`done`).

## Decisiones
- Mantener `lazy(() => import(...))` en `App.tsx` y `OperationsWorkspaceView.tsx` para preservar code splitting.
- Reutilizar `Map<string, ...>` directamente en `TopologyOverlays` (evitando conversiones innecesarias) y tipo `'saved' | 'pending' | 'saving' | 'error'` en `TopologyToolbar`.

## Verificación
- `npm run build --prefix web`: salida 0 (`767 modules transformed`, `index-DFWb7sN_.css`: `85.07 kB`).
- `npm test --prefix web`: 26/26 archivos, 77/77 tests superados (`TopologyView.render.test.tsx`, `TopologyView.ports.test.ts`, `CustomPanelsView.test.tsx`, etc.).

## Siguiente paso
- Commit del Paso 3 (si el usuario lo solicita) y Paso 4: reubicar archivos sueltos por dominio en `features/` y subcarpetas de `Broadcast.Core` / `Contracts` / `Persistence`.
