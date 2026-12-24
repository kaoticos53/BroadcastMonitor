# Spec: Renderizado de Signal Flow Estándar Broadcast con Navegación Jerárquica

- **Slug**: `broadcast-signal-flow-hierarchy`
- **Estado**: `done`
- **Fecha**: `2026-12-23`

## 1. Objetivo y No-Objetivos
- **Objetivo**:
  - Soportar diagramas de flujo de señal jerárquicos (`Macro` / `Detail`, *drill-down*, *breadcrumbs* y validación de fronteras `Subsystem.BoundaryPorts` ↔ `OffPageConnector`).
  - Renderizar bloques de equipo broadcast de 3 zonas: cabecera (nombre, estado, badges de `Rack` y `Patch/U`, indicador de subdiagrama), laterales (`IN/RX` izquierda, `OUT/TX` derecha, agrupados por tipo de interfaz y mostrando puertos libres como **`NC`**) y pie (`MARCA | MODELO`).
  - Enrutar cables con trazado ortogonal estricto, agrupación en buses troncales paralelos y doble *wire tag* obligatorio (salida origen + entrada destino) sin solapamientos.
  - Centralizar una paleta de colores de **alto contraste** en tema oscuro por `signalType` y agrupar equipos por contenedores de sala/zona (`Group`).
- **No-objetivos**:
  - No se añaden librerías externas de layout/grafos pesadas.
  - No se modifica el esquema SQLite (`TopologyLayouts.LayoutJson` almacena los nuevos campos opcionales de forma retrocompatible).
  - No se alteran protocolos ni drivers de dispositivos.

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | Ampliar `Topology.cs` (retrocompatible), añadir `TopologyHierarchy.cs` puro y actualizar `SignalPathTracer.cs`. | Sí (cero dependencias externas/E/S) |
| `Broadcast.Contracts` | Sin cambios. | N/A |
| `Broadcast.Transports` | Sin cambios. | N/A |
| `Broadcast.Protocols` | Sin cambios. | N/A |
| `Broadcast.Drivers` | Sin cambios. | N/A |
| `Broadcast.Infrastructure` | Persistir `ParentTopologyId` y `ViewLevel` en `TopologyPayload` de `SqliteTopologyRepository.cs`. | Sí |
| `Broadcast.Api` | Ampliar `SaveTopologyRequest`, validar ciclos y añadir `GET /api/topologies/{topologyId}/hierarchy` en `MonitoringEndpoints.cs`. | Sí (sin sockets) |
| `profiles/` | Sin cambios. | N/A |
| `web/` | `signalPalette.ts`, `topologyHierarchy.ts`, `busRouting.ts`, `components/topology/*`, integración en `TopologyView.tsx`, `TopologyInspector.tsx`, `styles.css`. | Sí |

## 3. Contratos, DTOs o Esquema Declarativo
- `SignalType`: añade `AudioAnalog`, `AudioAes`, `AudioDante`, `Hdmi`, `Ethernet`, `Rf`.
- `TopologyNodeKind`: añade `Subsystem`, `OffPageConnector`.
- `TopologyViewLevel`: `Detail = 0`, `Macro = 1`.
- `BoundaryPortRef(Id, Label, Direction, SignalType, PortGroup?, WireLabel?, OffPageNodeId?, TargetLabel?)`.
- `TopologyNodePosition`: añade opcionales `ChildTopologyId`, `RackLocation`, `PatchPanelRef`, `Brand`, `Model`, `Width`, `Height`, `BoundaryPorts`, `OffPageDirection`, `OffPageTargetLabel`, `LinkedBoundaryPortId`, `LinkedTopologyId`, `SignalType`.
- `TopologyEdge`: añade opcionales `WireLabel`, `BusGroupId`, `PortGroup`, `AggregatedCount`, `AggregatedSummary`.
- `TopologyLayout` / `TopologySummary` / `SaveTopologyRequest`: añaden opcionales `ParentTopologyId`, `ViewLevel`.
- Nuevo endpoint: `GET /api/topologies/{topologyId}/hierarchy` (`Viewer`) → `TopologyHierarchyReport`.
- Confirmar: sin `IDevice` monolítica, sin OIDs SNMP literales en `.cs`, sin sockets en `Broadcast.Api`.

## 4. Plan TDD (Red → Green → Refactor)
- [ ] **Red**: `TopologyHierarchyTests.cs`, `busRouting.test.ts`, `topologyHierarchy.test.ts`, ampliación de `topologyLayout.test.ts` y `TopologyView.ports.test.ts`.
- [ ] **Green**: Implementación mínima por capa (`Core` → `Infrastructure` → `Api` → `web/`).
- [ ] **Refactor**: limpieza, 0 warnings, verificar `dotnet build`, `dotnet test`, `npm test --prefix web`, `npm run build --prefix web`.

## 5. Criterios de Aceptación
- [ ] Topologías legacy deserializan intactas y `default` sigue funcionando sin migración manual.
- [ ] `PUT /api/topologies/{id}` rechaza ciclos de jerarquía con `400 BadRequest` y `GET /api/topologies/{id}/hierarchy` reporta *breadcrumbs*, hijos y desajustes de frontera.
- [ ] Bloques de equipo muestran cabecera (`Rack`, `Patch/U`), puertos `IN`/`OUT` agrupados con **`NC`** en libres y pie `MARCA | MODELO`.
- [ ] Buses troncales dibujan rutas ortogonales con chaflán uniforme y doble *wire tag* sin solapamientos en puertos densos.
- [ ] Navegación *drill-down* entre niveles `Macro` y `Detail` con *breadcrumbs* y sincronización de `OffPageConnector`.
