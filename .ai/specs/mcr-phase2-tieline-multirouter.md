# Spec: Fase A2 — Enrutamiento Automático por *Tie-Lines* (Multi-Router)

- **Slug**: `mcr-phase2-tieline-multirouter`
- **Estado**: `draft`
- **Fecha**: `2026-12-22`
- **Roadmap**: [evolution-roadmap.md](evolution-roadmap.md)

## 1. Objetivo y No-Objetivos
- **Objetivo**: Calcular y ejecutar rutas multi-salto entre dos routers cualesquiera unidos por *tie-lines* declaradas en `TopologyLayout` (p. ej. Videohub 40×40 → *tie-line* libre → Sirius SW-P-08 / NMOS ST 2110), evitando puertos bloqueados y realizando *rollback* *best-effort* si falla un salto intermedio.
- **No-objetivos**: No reserva *tie-lines* permanentemente en SQLite (se infiere disponibilidad por estado vivo/locks), ni modifica codecs ni transportes.

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | `TieLineHopCommand`, `TieLineRoutePlan`, `TieLineExecutionResult` y resolvedor puro `TieLinePathResolver` (BFS sobre `TopologyLayout` con guarda de ciclos y preferencias de nivel/libre). | Sí (cero dependencias externas) |
| `Broadcast.Contracts` | `ITieLineRoutingService` (`PlanRouteAsync`, `ExecuteRouteAsync`). | Sí (solo `Broadcast.Core`) |
| `Broadcast.Transports` | Ninguno. | N/A |
| `Broadcast.Protocols` | Ninguno. | N/A |
| `Broadcast.Drivers` | Ninguno. | N/A |
| `Broadcast.Infrastructure` | `TieLineRoutingService` (consulta `ITopologyRepository` + `IDeviceRegistry`, ejecuta saltos sobre `IRouterControl` y hace *rollback* de saltos previos ante fallo). | Sí |
| `Broadcast.Api` | Endpoints `POST /api/routing/tieline/plan` (`Viewer`) y `POST /api/routing/tieline/execute` (`Operator`, `AuditLogs`: `TIELINE_ROUTE_EXECUTE`). | Sí (cero sockets / `ITransport`) |
| `profiles/` | Ninguno. | N/A |
| `web/` | Nuevo `TieLineRouterPanel.tsx` (selector `Source Device/Port` → `Dest Device/Port`, preview de saltos/tie-lines y botón *Execute Multi-Hop Take*), integrado en `App.tsx` / `TopologyView.tsx`. | Sí |

## 3. Contratos, DTOs o Esquema Declarativo
- **`TieLineRouteRequest`**: `{ topologyId, sourceDeviceId, sourcePortIndex, targetDeviceId, targetPortIndex, level = "Video" }`.
- **`TieLineRoutePlan`**: `{ succeeded, hops: TieLineHopCommand[], error?, totalHops }`.
- **`TieLineExecutionResult`**: `{ allSucceeded, rolledBack, hopResults, executedAt }`.
- **Confirmación de reglas**: sin `IDevice` monolítica, sin OIDs SNMP literales en `.cs`, sin sockets en `Broadcast.Api`.

## 4. Plan TDD (Red → Green → Refactor)
- [ ] **Red**:
  - `TieLinePathResolverTests` (puro): salto único, 2+ saltos a través de router intermedio, *tie-line* con destino bloqueado → elige alternativa libre, sin ruta libre → `succeeded = false` con mensaje claro, grafo con ciclos no entra en bucle infinito.
  - `TieLineRoutingServiceTests` (routers fake `IRouterControl`): ejecución completa en orden y *rollback* *best-effort* al fallar el salto 2.
  - `TieLineApiIntegrationTests`: `/plan` (`Viewer`), `/execute` (`Operator`), `403` para `Viewer` en `/execute`, `409` si se bloquea una *tie-line* y registro `TIELINE_ROUTE_EXECUTE` en `AuditLogs`.
- [ ] **Green**: implementar `Core` → `Contracts` → `Infrastructure` → `Api` → `web/`.
- [ ] **Refactor**: 0 warnings; ejecutar `dotnet build`, `dotnet test` y `npm run build --prefix web`.

## 5. Criterios de Aceptación
- [ ] `TieLinePathResolver` evita destinos bloqueados y ciclos, devolviendo rutas deterministas.
- [ ] Ante fallo en un salto posterior, `TieLineRoutingService` intenta restaurar los crosspoints previos y reporta el resultado exacto.
- [ ] `TieLineRouterPanel` muestra claramente cada salto antes de ejecutar y actualiza la matriz/topología vía SignalR.
- [ ] `dotnet build`, `dotnet test` y `npm run build --prefix web` terminan con código 0.
