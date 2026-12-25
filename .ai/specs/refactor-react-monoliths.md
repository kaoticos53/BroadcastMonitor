# Spec: Descomponer monolitos React (`CustomPanelsView`, `App`, `TopologyView`)

- **Slug**: `refactor-react-monoliths`
- **Estado**: `done`
- **Fecha**: `2026-12-25`

## 1. Objetivo y No-Objetivos
- **Objetivo**: Reducir el tamaño y acoplamiento de los 3 mayores componentes React sin alterar funcionalidad, props públicas, `aria-label`s, keys de `localStorage` ni contratos de tests:
  1. `web/src/components/panels/CustomPanelsView.tsx` → extraer `PanelEditToolbar.tsx` y `WidgetInspector.tsx`.
  2. `web/src/App.tsx` → extraer `web/src/hooks/useMonitoringState.ts` y `web/src/components/OperationsWorkspaceView.tsx`.
  3. `web/src/components/TopologyView.tsx` → extraer `topology/topologyNodeBuilders.tsx`, `topology/TopologyToolbar.tsx` y `topology/TopologyOverlays.tsx`.
- **No-objetivos**: No se cambian reglas de negocio, comportamiento visual, dependencias ni backend. No se alteran los `useEffect`/`useRef` de autosave o render stability en `TopologyView`.

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.*` | Sin cambios | N/A |
| `profiles/` | Sin cambios | N/A |
| `web/` | Extracción de subcomponentes y hooks en `panels/`, `hooks/`, `components/` y `components/topology/` | Sí |

## 3. Contratos, DTOs o Esquema Declarativo
- `TopologyView.tsx` conserva `export { TopologyView, buildDevicePorts, formatPortConnectorPill };`.
- `CustomPanelsView.tsx` conserva su firma de props, `aria-label`s y textos de botones.
- `App.tsx` conserva `bm_active_view`, `bm.ops.panelOrder`, `bm.ops.collapsedPanels` y lazy-loading de vistas pesadas.

## 4. Plan TDD (Red → Green → Refactor)
- [ ] **Refactor**: extraer `PanelEditToolbar`, `WidgetInspector`, `useMonitoringState`, `OperationsWorkspaceView`, `topologyNodeBuilders`, `TopologyToolbar` y `TopologyOverlays`.
- [ ] **Green**: ejecutar `npm run build --prefix web` (`tsc -b && vite build`) y `npm test --prefix web` (`vitest run`).
- [ ] **Métricas**: registrar conteo de líneas antes/después.

## 5. Criterios de Aceptación
- [ ] Los 7 nuevos archivos están creados e integrados en sus contenedores padre.
- [ ] `npm run build --prefix web` finaliza con salida 0 y sin errores TypeScript.
- [ ] `npm test --prefix web` finaliza con salida 0 (**26/26 archivos, 77/77 tests**).
