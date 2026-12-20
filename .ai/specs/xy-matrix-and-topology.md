# Spec: Matriz XY Interactiva + Vista Sinóptico / Flujo de Señal (`@xyflow/react`) + `GET/PUT /api/topology`

- **Slug**: `xy-matrix-and-topology`
- **Estado**: `done`
- **Fecha**: `2026-12-20`

## 1. Objetivo y No-Objetivos
- **Objetivo**: Añadir una cuadrícula interactiva de Matriz XY para cualquier dispositivo `IRouterControl` (usando etiquetas reales `INPUT LABELS` / `OUTPUT LABELS`, resaltado de crosspoint activo, *Take* con un clic y filtros rápidos) y una vista de sinóptico/flujo de señal con `@xyflow/react` cuyos nodos se colorean en tiempo real según estado/alarmas vía SignalR y cuya disposición (posiciones x/y y enlaces) se persiste en SQLite mediante `GET/PUT /api/topology`.
- **No-objetivos**: No incluye enrutamiento automático al dibujar enlaces en el sinóptico, multi-vista por sala ni cambios en `Broadcast.Transports`, `Broadcast.Protocols` o `Broadcast.Drivers`.

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | Records inmutables `TopologyNodePosition`, `TopologyEdge`, `TopologyLayout`. | Sí (cero dependencias) |
| `Broadcast.Contracts` | Interfaz `ITopologyRepository`. | Sí (solo `Broadcast.Core`) |
| `Broadcast.Transports` | Ninguno. | N/A |
| `Broadcast.Protocols` | Ninguno. | N/A |
| `Broadcast.Drivers` | Ninguno. | N/A |
| `Broadcast.Infrastructure` | `TopologyLayoutEntity`, `DbSet<TopologyLayoutEntity>` en `AppDbContext`, `SqliteTopologyRepository`. | Sí |
| `Broadcast.Api` | `SaveTopologyRequest`, registro DI e inicialización idempotente de `TopologyLayouts` en `Program.cs`, `GET/PUT /api/topology` en `MonitoringEndpoints.cs`. | Sí (cero sockets / `ITransport`) |
| `profiles/` | Ninguno. | N/A |
| `web/` | Dependencia `@xyflow/react`, tipos/API de topología, Matriz XY en `RouterMatrixPanel.tsx`, nuevo `TopologyView.tsx`, selector de vista `Operations` / `Signal Flow` en `App.tsx`, estilos en `styles.css`. | Sí |

## 3. Contratos, DTOs o Esquema Declarativo
- **Tabla `TopologyLayouts`**: `Id` (PK texto, `"default"`), `LayoutJson` (JSON `{ nodes, edges }`), `UpdatedAt` (`INTEGER` con `DateTimeOffsetToBinaryConverter`).
- **Endpoints HTTP**:
  - `GET /api/topology` → `TopologyLayout` (`nodes`, `edges`, `updatedAt`).
  - `PUT /api/topology` → guarda atómicamente `nodes` y `edges` (valida `DeviceId`, coordenadas finitas y `Id`/`SourceDeviceId`/`TargetDeviceId`; `400 BadRequest` si falla).
- **Confirmación de reglas**: sin `IDevice` monolítica, sin OIDs SNMP literales en `.cs`, sin sockets ni `ITransport` en `Broadcast.Api`.

## 4. Plan TDD (Red → Green → Refactor)
- [x] **Red**: `TopologyTests` (repositorio SQLite y endpoints `GET/PUT /api/topology` + validaciones `400`).
- [x] **Green**: Implementar `Core` → `Contracts` → `Infrastructure` → `Api` → `web/` (Matriz XY y `TopologyView`).
- [x] **Refactor**: 0 warnings, verificar `dotnet build`, `dotnet test` y `npm run build --prefix web`.

## 5. Criterios de Aceptación
- [x] Matriz XY funciona genéricamente para cualquier `IRouterControl` con etiquetas reales, filtros rápidos, resaltado activo y *Take* con un clic.
- [x] Sinóptico `@xyflow/react` permite arrastrar nodos, crear/eliminar enlaces y colorear nodos en tiempo real vía SignalR (`Connected` verde, `Warning` ámbar, `Critical`/`Disconnected` rojo).
- [x] `GET/PUT /api/topology` persiste y recupera posiciones x/y y enlaces en SQLite.
- [x] `dotnet build`, `dotnet test` y `npm run build --prefix web` terminan con código 0.
