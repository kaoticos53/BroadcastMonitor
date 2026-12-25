# Spec: Dividir `MonitoringEndpoints.cs` en módulos por dominio

- **Slug**: `refactor-monitoring-endpoints`
- **Estado**: `done`
- **Fecha**: `2026-12-25`

## 1. Objetivo y No-Objetivos
- **Objetivo**: Descomponer `src/Broadcast.Api/Endpoints/MonitoringEndpoints.cs` (2.295 líneas, 51 rutas HTTP) en 7 archivos cohesivos por dominio en `src/Broadcast.Api/Endpoints/`: `SystemEndpoints.cs`, `DeviceEndpoints.cs`, `RoutingEndpoints.cs`, `SalvoEndpoints.cs`, `TelemetryAndAlarmEndpoints.cs`, `TopologyEndpoints.cs` y `TopologySignalsEndpoints.cs`.
- **No-objetivos**: No se altera ninguna ruta HTTP, código de estado, DTO, política de autorización, orden funcional ni lógica interna de los handlers. No se modifica ninguna otra capa ni el frontend.

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | Sin cambios | N/A |
| `Broadcast.Contracts` | Sin cambios | N/A |
| `Broadcast.Transports` | Sin cambios | N/A |
| `Broadcast.Protocols` | Sin cambios | N/A |
| `Broadcast.Drivers` | Sin cambios | N/A |
| `Broadcast.Infrastructure` | Sin cambios | N/A |
| `Broadcast.Api` | Split de `MonitoringEndpoints.cs` en 7 archivos `*Endpoints.cs` y registro en `Program.cs` | Sí |
| `profiles/` | Sin cambios | N/A |
| `web/` | Sin cambios | N/A |

## 3. Contratos, DTOs o Esquema Declarativo
- Las 51 rutas `/api/...` y sus políticas (`AllowAnonymous`, `Viewer`, `Operator`, `Admin`) permanecen idénticas.
- Se mantiene el namespace `Broadcast.Api.Endpoints` y el prefijo `var api = app.MapGroup("/api");`.
- `TopologyEndpoints.TopologySlugRegex` pasa a `internal static readonly Regex` para reutilizarlo en `TopologySignalsEndpoints.cs` sin duplicarlo.
- Confirmar: sin `IDevice` monolítica, sin OIDs SNMP literales en `.cs`, sin sockets en `Broadcast.Api`.

## 4. Plan TDD (Red → Green → Refactor)
- [ ] **Verificación previa / Refactor**: mover los handlers y helpers sin alterar lógica, actualizar `Program.cs` y eliminar `MonitoringEndpoints.cs`.
- [ ] **Green**: ejecutar `dotnet build BroadcastMonitor.sln` (0 advertencias, 0 errores) y `dotnet test BroadcastMonitor.sln --no-build` (100% en verde).
- [ ] **Comprobación de rutas**: confirmar con `rg` que las 51 rutas exactas siguen registradas en los 7 archivos.

## 5. Criterios de Aceptación
- [ ] `src/Broadcast.Api/Endpoints/MonitoringEndpoints.cs` eliminado y reemplazado por los 7 archivos por dominio.
- [ ] `Program.cs` registra `MapSystemEndpoints`, `MapDeviceEndpoints`, `MapRoutingEndpoints`, `MapSalvoEndpoints`, `MapTelemetryAndAlarmEndpoints`, `MapTopologyEndpoints` y `MapTopologySignalsEndpoints`.
- [ ] `dotnet build BroadcastMonitor.sln` finaliza con código de salida 0, 0 advertencias y 0 errores.
- [ ] `dotnet test BroadcastMonitor.sln --no-build` finaliza con código de salida 0, 0 errores y 0 omitidos.
- [ ] Exactamente 51 rutas `api.Map(Get|Post|Put|Delete)` verificadas en los 7 nuevos archivos.
