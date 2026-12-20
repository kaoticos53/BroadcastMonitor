# Spec: Operación MCR avanzada (`IRouterLockControl` y *Salvos* multi-crosspoint)

- **Slug**: `phase3-mcr-lock-and-salvos`
- **Estado**: `done`
- **Fecha**: `2026-12-20`

## 1. Objetivo y No-Objetivos
- **Objetivo**: Añadir controles críticos de operación MCR respetando ISP estricto:
  1. Capacidad segregada `IRouterLockControl` (`SetOutputLockAsync`) implementada únicamente por `VideohubDriver` y `SimulatedRouterDriver` (no por `Swp08Driver` ni `NmosRouterDriver`).
  2. *Salvos* de enrutamiento multi-crosspoint persistidos en SQLite (`Salvos`) con CRUD y ejecución por lotes que informa éxito/fallo parcial por entrada.
  3. Endpoints HTTP y UI (`RouterMatrixPanel` toggle de candado cuando existe `RouterLockControl` + nuevo `SalvoPanel.tsx`).
- **No-objetivos**:
  - Sin autenticación/RBAC ni log de auditoría (corresponden a Fase 5).
  - Sin lock artificial en `Swp08Driver` o `NmosRouterDriver` si sus protocolos/drivers no lo exponen.

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | `RoutingSalvo.cs` (`SalvoEntry`, `RoutingSalvo`, `SalvoEntryExecutionResult`, `SalvoExecutionResult`). | Sí (cero dependencias) |
| `Broadcast.Contracts` | `IRouterLockControl.cs` y `Persistence/ISalvoRepository.cs`. | Sí (solo `Broadcast.Core`) |
| `Broadcast.Transports` | Sin cambios. | Sí |
| `Broadcast.Protocols` | Sin cambios. | Sí |
| `Broadcast.Drivers` | `VideohubDriver` y `SimulatedRouterDriver` implementan `IRouterLockControl`. | Sí |
| `Broadcast.Infrastructure` | `InMemoryDeviceRegistry` resuelve `"RouterLockControl"`; `SalvoEntity`, `AppDbContext.Salvos`, `SqliteSalvoRepository`. | Sí |
| `Broadcast.Api` | DI `ISalvoRepository` + `CREATE TABLE IF NOT EXISTS "Salvos"` en `Program.cs`; DTOs `SetOutputLockRequest`/`UpsertSalvoRequest`; endpoints `lock`/`unlock` y `/api/salvos`. | Sí (solo `IRouterControl`, `IRouterLockControl`, `ISalvoRepository`) |
| `web/` | Tipos, `apiClient`, `onToggleLock` en `RouterMatrixPanel.tsx`, nuevo `SalvoPanel.tsx`, integración en `App.tsx` y estilos en `styles.css`. | Sí |

## 3. Contratos, DTOs o Esquema Declarativo
- `IRouterLockControl`: `Task<Crosspoint> SetOutputLockAsync(int destinationIndex, bool isLocked, string level = "Video", bool forceUnlock = false, CancellationToken cancellationToken = default)`.
- `ISalvoRepository`: `GetAllAsync`, `GetByIdAsync`, `UpsertAsync`, `DeleteAsync`.
- API:
  - `POST /api/devices/{deviceId}/outputs/{destinationIndex:int}/lock`
  - `POST /api/devices/{deviceId}/outputs/{destinationIndex:int}/unlock`
  - `GET /api/salvos`, `POST /api/salvos`, `PUT /api/salvos/{salvoId}`, `DELETE /api/salvos/{salvoId}`, `POST /api/salvos/{salvoId}/execute`
- Confirmar: sin `IDevice` monolítica, sin OIDs SNMP literales en `.cs`, sin sockets/`ITransport` en `Broadcast.Api`.

## 4. Plan TDD (Red → Green → Refactor)
- [x] **Red**: `McrLockAndSalvosTests` (Videohub lock/unlock + negativos ISP para SW-P-08/NMOS, `SimulatedRouterDriver`, `SqliteSalvoRepository` en memoria, endpoints lock/unlock/salvos con fallo parcial).
- [x] **Green**: `IRouterLockControl` en `VideohubDriver`/`SimulatedRouterDriver`, `InMemoryDeviceRegistry`, `SqliteSalvoRepository`, `MonitoringEndpoints`.
- [x] **Green**: `RouterMatrixPanel` lock toggles y `SalvoPanel.tsx`.
- [x] **Refactor**: 0 advertencias, `dotnet build`, `dotnet test`, `npm run build` y auditoría de `Broadcast.Api`.

## 5. Criterios de Aceptación
- [x] Solo `VideohubDriver` y `SimulatedRouterDriver` exponen `"RouterLockControl"`.
- [x] Salvos persisten en SQLite y devuelven resultados parciales precisos si una salida está bloqueada.
- [x] `dotnet build`, `dotnet test` y `npm run build` finalizan con código 0.
