# Sesión 2026-12-23 — Broadcast Signal Flow CAD & Navegación Jerárquica

## Objetivo
Refactorizar el motor de renderizado de *Signal Flow* al estándar broadcast profesional: jerarquía multi-nivel (`Macro`/`Detail` con *drill-down* y *breadcrumbs*), bloques de equipo de 3 zonas (`Rack`/`Patch`, puertos `IN`/`OUT` agrupados con `NC` en libres, pie `MARCA | MODELO`), enrutado ortogonal con buses troncales, doble *Wire Tag* sin solapamientos, paleta de alto contraste y contenedores de sala.

## Cambios Clave
- **Spec**: `.ai/specs/broadcast-signal-flow-hierarchy.md`.
- **Backend** (0 cambios en `Contracts`/`Transports`/`Protocols`/`Drivers`, sin migración SQLite):
  - `src/Broadcast.Core/Topology.cs`, `src/Broadcast.Core/TopologyHierarchy.cs`, `src/Broadcast.Core/SignalPathTracer.cs`.
  - `src/Broadcast.Infrastructure/Persistence/SqliteTopologyRepository.cs`.
  - `src/Broadcast.Api/Models/ApiDtos.cs`, `src/Broadcast.Api/Endpoints/MonitoringEndpoints.cs` (`GET /api/topologies/{id}/hierarchy`, anti-ciclos en `PUT`).
  - `tests/Broadcast.Tests/TopologyHierarchyTests.cs` (7 tests).
- **Frontend**:
  - `web/src/types/broadcast.ts`, `web/src/services/apiClient.ts`.
  - `web/src/utils/signalPalette.ts`, `web/src/utils/topologyHierarchy.ts`, `web/src/utils/busRouting.ts`, `web/src/utils/topologyLayout.ts`, `web/src/utils/signalPath.ts`.
  - `web/src/components/topology/{types,EquipmentBlockNode,SubsystemBlockNode,OffPageConnectorNode,RoomContainerNode,BroadcastWireEdge,TopologyBreadcrumbs}.tsx`.
  - `web/src/components/TopologyView.tsx`, `web/src/components/TopologyInspector.tsx`, `web/src/styles.css`.
  - Tests: `web/src/utils/busRouting.test.ts`, `web/src/utils/topologyHierarchy.test.ts`, ampliados `topologyLayout.test.ts` y `TopologyView.ports.test.ts`.

## Decisiones
- Tema oscuro (`#0d1117`) con colores de señal de alto contraste (`#e879f9`/`#a855f7`/`#d946ef` vídeo, `#4ade80`/`#22c55e`/`#10b981`/`#f87171` audio/Dante, `#60a5fa`/`#22d3ee`/`#cbd5e1` control/Ethernet/RF).
- Puertos desconectados se siguen dibujando y se marcan con **`NC`**.
- Vistas `Macro` o subdiagramas (`parentTopologyId != null`) muestran solo los nodos colocados explícitamente; la vista plana `default` conserva retrocompatibilidad total.
- UX jerárquica ágil: `+ Subsystem` auto-crea el subdiagrama hijo con slug único (`generateUniqueSubdiagramSlug`), el botón `+ Abrir` / doble clic crea y abre bloques sin vincular, y el *drill-down* / *breadcrumbs* autoguardan cambios pendientes antes de navegar.

## Verificación
- `dotnet build -c Release BroadcastMonitor.sln`: 0 advertencias, 0 errores.
- `dotnet test -c Release BroadcastMonitor.sln --no-build --filter "VirtualHardwareSurfacesTests|TopologyHierarchyTests|TopologyTests"`: 16/16 superadas (en corrida completa 280/281 por flake paralelo preexistente `Task.Delay(100)` en `VirtualHardwareSurfacesTests`).
- `npm test --prefix web`: 13/13 suites, 45/45 tests superados.
- `npm run build --prefix web`: exit 0 (`TopologyView` 110.73 kB, `index` 102.25 kB).
- Auditoría `AGENTS.md`: `OIDs=0`, 0 cambios en capas inferiores.

## Siguiente Paso
Validación visual en vivo con `.\run.ps1` creando una vista `Macro` (`Estudio 1`) con *drill-down* a subdiagrama y buses troncales.
