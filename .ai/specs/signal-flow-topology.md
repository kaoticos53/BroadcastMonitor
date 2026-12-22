# Spec: Signal Flow Topology (Multi-Vista, Enlaces por Puerto, Trazado y Propagación de Fallos)

- **Slug**: `signal-flow-topology`
- **Estado**: `done`
- **Fecha**: `2026-12-22`

## 1. Objetivo y No-Objetivos
- **Objetivo**: Evolucionar el editor MVP de sinópticos (`xy-matrix-and-topology`) hacia un **Signal Flow Topology** completo:
  - Enlaces tipados por señal (`Sdi`, `St2110`, `Audio`, `Tally`, `Control`, `Power`, `Reference`, `Generic`) con vinculación opcional a puerto origen/destino (`SourcePortIndex`/`TargetPortIndex`) y nivel (`Level`).
  - Nodos virtuales (`VirtualSource`, `VirtualDestination`) y zonas/grupos (`Group`).
  - Trazado puro *end-to-end* multi-salto y propagación de fallos aguas abajo (`SignalPathTracer` en `Broadcast.Core` + espejo cliente en `web/`).
  - Topologías multi-vista en SQLite (`GET/PUT/DELETE /api/topologies/{topologyId}`), manteniendo retrocompatibilidad total con `GET/PUT /api/topology` (`"default"`).
  - Snapshot agregado en vivo `GET /api/topology/live-state` y sincronización en tiempo real mediante evento SignalR `TopologyUpdated`.
  - Inspector lateral editable, auto-layout jerárquico izquierda → derecha, overlays en vivo (rutas/locks, tally LEDs, KPIs), *Quick Route & Lock*, import/export JSON y conciencia RBAC.
- **No-objetivos**: No incluye cambios en `Broadcast.Transports`, `Broadcast.Protocols` ni `Broadcast.Drivers`; no realiza auto-enrutamiento automático al dibujar enlaces; no introduce migraciones destructivas en SQLite ni paquetes NuGet nuevos.

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | Enums `SignalType` y `TopologyNodeKind`; ampliación retrocompatible de `TopologyNodePosition`, `TopologyEdge`, `TopologyLayout`; nuevo `TopologySummary` y trazador puro `SignalPathTracer`. | Sí (cero dependencias externas) |
| `Broadcast.Contracts` | Ampliación de `ITopologyRepository` con `ListAsync`, `GetByIdAsync`, `SaveAsync(id, layout)` y `DeleteAsync`. | Sí (solo `Broadcast.Core`) |
| `Broadcast.Transports` | Ninguno. | N/A |
| `Broadcast.Protocols` | Ninguno. | N/A |
| `Broadcast.Drivers` | Ninguno. | N/A |
| `Broadcast.Infrastructure` | `SqliteTopologyRepository` con `JsonStringEnumConverter`, metadatos `Name`/`Description` en `LayoutJson` y CRUD multi-vista sobre `TopologyLayouts`. | Sí |
| `Broadcast.Api` | Evento `TopologyUpdated` en `MonitoringHubEvents`; `SaveTopologyRequest` ampliado, `TopologyUpdatedNotification`, `TopologyLiveStateDto`; endpoints `/api/topologies`, `/api/topologies/{topologyId}`, `/api/topology/live-state`; auditoría y RBAC. | Sí (cero sockets / `ITransport`) |
| `profiles/` | Ninguno. | N/A |
| `web/` | Tipos/API/SignalR; utilidades puras `topologyLayout.ts` y `signalPath.ts`; componente `TopologyInspector.tsx`; mejora de `TopologyView.tsx`; integración en `App.tsx` y estilos en `styles.css`. | Sí |

## 3. Contratos, DTOs o Esquema Declarativo
- **`Broadcast.Core/Topology.cs`**:
  - `SignalType`: `Generic`, `Sdi`, `St2110`, `Audio`, `Tally`, `Control`, `Power`, `Reference`.
  - `TopologyNodeKind`: `Device`, `VirtualSource`, `VirtualDestination`, `Group`.
  - `TopologyNodePosition(DeviceId, X, Y, Kind = Device, Label = null, Subtitle = null, GroupId = null)`.
  - `TopologyEdge(Id, SourceDeviceId, TargetDeviceId, Label = null, SignalType = Generic, SourcePortIndex = null, TargetPortIndex = null, Level = null)`.
  - `TopologyLayout(Nodes, Edges, UpdatedAt, Id = "default", Name = "Default", Description = null)`.
  - `TopologySummary(Id, Name, Description, NodeCount, EdgeCount, UpdatedAt)`.
- **`Broadcast.Core/SignalPathTracer.cs`**: `TraceNode`, `TraceEdge`, `ComputeDownstreamImpact` con protección contra ciclos.
- **Endpoints HTTP**:
  - `GET /api/topology` (`Viewer`) y `PUT /api/topology` (`Admin`) → delegados en `"default"`.
  - `GET /api/topologies` (`Viewer`) → `IReadOnlyList<TopologySummary>`.
  - `GET /api/topologies/{topologyId}` (`Viewer`) → `TopologyLayout` (`404` si no existe, excepto `"default"`).
  - `PUT /api/topologies/{topologyId}` (`Admin`) → valida slug `^[a-zA-Z0-9_-]{1,64}$`, nodos únicos y finitos, puertos `>= 0`; guarda, audita `TOPOLOGY_SAVE` y emite SignalR `TopologyUpdated`.
  - `DELETE /api/topologies/{topologyId}` (`Admin`) → rechaza `"default"` (`400`), elimina, audita `TOPOLOGY_DELETE` y emite SignalR `TopologyUpdated(Deleted: true)`.
  - `GET /api/topology/live-state` (`Viewer`) → `TopologyLiveStateDto`.
- **Confirmación de reglas**: sin `IDevice` monolítica, sin OIDs SNMP literales en `.cs`, sin sockets ni `ITransport` en `Broadcast.Api`, sin alterar constructores existentes de records públicos.

## 4. Plan TDD (Red → Green → Refactor)
- [x] **Red**: `SignalPathTracerTests` (trazado 1-hop/multi-hop, nivel, puertos, ciclos, impacto aguas abajo) y ampliación de `TopologyTests` (JSON legacy, multi-vista, validaciones, `live-state`, SignalR `TopologyUpdated`, RBAC).
- [x] **Green**: Implementar `Core` → `Contracts` → `Infrastructure` → `Api` → `web/`.
- [x] **Refactor**: 0 warnings, verificar `dotnet build`, `dotnet test`, `npm run build --prefix web` y auditorías de `AGENTS.md`.

## 5. Criterios de Aceptación
- [x] Layouts legacy `{ deviceId, x, y }` y `{ id, sourceDeviceId, targetDeviceId, label }` deserializan sin errores con valores por defecto.
- [x] `SignalPathTracer` resuelve rutas multi-salto y propagación de fallos sin bucles infinitos ante ciclos.
- [x] Multi-vista CRUD (`/api/topologies`) persiste en SQLite, protege `"default"` frente a borrado, audita operaciones y difunde `TopologyUpdated` por SignalR.
- [x] `GET /api/topology/live-state` agrega `ports`, `crosspoints`, `tallies` y `parameters` sin fallar ante un driver defectuoso.
- [x] `TopologyView` soporta tipos de señal, vinculación de puertos, nodos virtuales/grupos, inspector lateral, trazado en vivo, propagación de fallos, overlays, auto-layout L→R, Quick Route/Lock, import/export JSON y modo solo lectura RBAC.
- [x] `dotnet build`, `dotnet test` y `npm run build --prefix web` finalizan con código 0 y 0 warnings.
