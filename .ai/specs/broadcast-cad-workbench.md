# Spec: Broadcast CAD Workbench (Opción 3 — Fases 1 y 2)

- **Slug**: `broadcast-cad-workbench`
- **Estado**: `done`
- **Fecha**: `2026-12-23`

## 1. Objetivo y No-Objetivos
- **Objetivo**:
  - **Fase 1 (Ergonomía CAD Base + Puertos Dinámicos)**:
    - Panel lateral izquierdo colapsable con **Árbol de Hojas** (`buildSheetTree`) y **Librería Arrastrable** (*Drag & Drop* directo al cursor, cero `window.prompt()`).
    - Vínculo explícito de aristas a pines de frontera (`SourceBoundaryPortId`, `TargetBoundaryPortId`) y sincronización automática hijo → padre en `PUT /api/topologies/{id}?syncParent=true`.
    - Botones **`+ IN`** / **`+ OUT`** y *drop-to-pin* en bloques `Subsystem`, **Drag-into-Room** automático y edición inline en doble clic.
  - **Fase 2 (Refactoring Espacial CAD Avanzado)**:
    - **Encapsular selección en Bloque** (`Ctrl+G` o barra contextual) conservando cables internos, entrantes y salientes.
    - **Drag-into-Block** para mover un equipo dentro de un bloque existente convirtiendo sus conexiones externas en pines de frontera.
    - **Quick-Add Canvas Menu** (clic derecho en lienzo o tecla `A`) y atajos CAD (`F`, `L`, `B`, `F2`, `Ctrl+G`, `Escape`).
- **No-objetivos**:
  - Sin cambios en `Broadcast.Contracts`, `Broadcast.Transports`, `Broadcast.Protocols`, `Broadcast.Drivers` ni `Broadcast.Infrastructure`.
  - Sin migración de esquema SQLite (todo se serializa en `TopologyLayouts.LayoutJson`).

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | Añadir `SourceBoundaryPortId`/`TargetBoundaryPortId` a `TopologyEdge` y `SyncParentForChild` a `TopologyHierarchy.cs`. | Sí |
| `Broadcast.Contracts` | Sin cambios. | N/A |
| `Broadcast.Transports` | Sin cambios. | N/A |
| `Broadcast.Protocols` | Sin cambios. | N/A |
| `Broadcast.Drivers` | Sin cambios. | N/A |
| `Broadcast.Infrastructure` | Sin cambios. | N/A |
| `Broadcast.Api` | Soporte opcional `?syncParent=true` en `PUT /api/topologies/{topologyId}` (`MonitoringEndpoints.cs`). | Sí |
| `profiles/` | Sin cambios. | N/A |
| `web/` | `topologyHierarchy.ts`, `topologyEncapsulation.ts`, `TopologyWorkbenchSidebar.tsx`, `CanvasQuickAddMenu.tsx`, mejoras en nodos CAD, `TopologyView.tsx` y `styles.css`. | Sí |

## 3. Contratos, DTOs o Esquema Declarativo
- `TopologyEdge`: nuevos campos opcionales `SourceBoundaryPortId`, `TargetBoundaryPortId`.
- `PUT /api/topologies/{topologyId}?syncParent=true`: actualiza automáticamente los `BoundaryPorts` y resúmenes agregados de los bloques `Subsystem` padres vinculados al hijo guardado y emite `TopologyUpdated` por SignalR.
- Confirmar: sin `IDevice` monolítica, sin OIDs SNMP literales en `.cs`, sin sockets en `Broadcast.Api`.

## 4. Plan TDD (Red → Green → Refactor)
- [ ] **Red**: tests de `SourceBoundaryPortId`/`TargetBoundaryPortId` y `?syncParent=true` en `TopologyHierarchyTests.cs`; tests de `buildSheetTree`/`computeMacroEdgeSummary` en `topologyHierarchy.test.ts`; tests de encapsulación/drag-into-block/hit-testing en `topologyEncapsulation.test.ts`.
- [ ] **Green**: implementación mínima en `Core` → `Api` → `web/`.
- [ ] **Refactor**: limpieza, 0 warnings, verificar `dotnet build`, `dotnet test`, `npm test --prefix web`, `npm run build --prefix web`.

## 5. Criterios de Aceptación
- [ ] Arrastrar equipos, bloques, puertos `IN`/`OUT` o salas desde la librería coloca el elemento bajo el cursor sin `window.prompt()`.
- [ ] Al guardar un subdiagrama hijo con `?syncParent=true`, los pines del bloque padre se actualizan automáticamente y `GET /api/topologies/{parent}/hierarchy` reporta 0 desajustes.
- [ ] Encapsular selección (`Ctrl+G`) y soltar un equipo dentro de un bloque preservan el 100 % de las conexiones externas e internas.
- [ ] `dotnet build`, `dotnet test`, `npm test --prefix web` y `npm run build --prefix web` en verde (`0` chunks > 500 kB).
