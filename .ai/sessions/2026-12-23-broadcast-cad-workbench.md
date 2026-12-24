# Sesión 2026-12-23 — Broadcast CAD Workbench (Opción 3, Fases 1 y 2)

## Objetivo
Implementar las Fases 1 y 2 del plan ergonómico CAD/EDA para *Signal Flow Topology*: panel lateral izquierdo (árbol de hojas + librería Drag & Drop), puertos de bloque 100 % dinámicos bidireccionales, Drag-into-Room, Drag-into-Block, Encapsular selección (`Ctrl+G`), menú Quick-Add y atajos CAD sin `window.prompt()`.

## Cambios Clave
- **Spec**: `.ai/specs/broadcast-cad-workbench.md`.
- **Backend**:
  - `src/Broadcast.Core/Topology.cs` (`SourceBoundaryPortId`, `TargetBoundaryPortId`).
  - `src/Broadcast.Core/TopologyHierarchy.cs` (`ExtractBoundaryPortsFromChild` con `WireLabel`, `SyncParentForChild`).
  - `src/Broadcast.Api/Endpoints/MonitoringEndpoints.cs` (`?syncParent=true` en `PUT /api/topologies/{id}`).
  - `tests/Broadcast.Tests/TopologyHierarchyTests.cs` (+2 tests).
- **Frontend**:
  - `web/src/types/broadcast.ts`, `web/src/services/apiClient.ts` (`saveTopologyById(..., { syncParent })`).
  - `web/src/utils/topologyHierarchy.ts` (`buildSheetTree`, `computeMacroEdgeSummary`) + tests.
  - `web/src/utils/topologyEncapsulation.ts` (`encapsulateSelectionIntoSubsystem`, `moveNodeIntoSubsystem`, `findContainingRoom`, `findDropSubsystem`) + `topologyEncapsulation.test.ts`.
  - `web/src/components/topology/{TopologyWorkbenchSidebar,CanvasQuickAddMenu}.tsx`.
  - Mejorados `types.ts`, `SubsystemBlockNode.tsx`, `OffPageConnectorNode.tsx`, `RoomContainerNode.tsx`, `TopologyView.tsx`, `styles.css`.

## Decisiones
- Los flujos de creación, colocación, encapsulado y renombrado eliminan `window.prompt()`.
- Al guardar una hoja hija se envía `?syncParent=true`, eliminando la necesidad de pulsar `Sync Boundaries` manualmente.
- Atajos CAD (`A`, `F`, `B`, `Ctrl+G`, `Escape`) ignoran eventos cuando el foco está en un campo de texto/selector.

## Verificación
- `dotnet build -c Release BroadcastMonitor.sln`: 0 advertencias, 0 errores.
- `dotnet test -c Release BroadcastMonitor.sln --no-build --filter "TopologyHierarchyTests|TopologyTests"`: 15/15 superadas.
- `npm test --prefix web`: 14/14 suites, 50/50 tests superados.
- `npm run build --prefix web`: exit 0 (`TopologyView` 139.87 kB, `index` 102.31 kB).
- Auditoría `AGENTS.md`: `OIDs=0`, 0 cambios en `Contracts`/`Transports`/`Protocols`/`Drivers`.

## Siguiente Paso
Prueba visual e interactiva con `.\run.ps1`.
