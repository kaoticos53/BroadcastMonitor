# Sesión 2026-12-25 — Split de `MonitoringEndpoints.cs` (Paso 1)

## Objetivo
- Descomponer el monolito `src/Broadcast.Api/Endpoints/MonitoringEndpoints.cs` (2.295 líneas, 51 rutas HTTP) en módulos cohesivos por dominio sin alterar contratos, rutas ni políticas de autorización.

## Cambios clave
- `src/Broadcast.Api/Endpoints/SystemEndpoints.cs` (3 rutas: `/health`, `/audit`, `/metrics/availability`).
- `src/Broadcast.Api/Endpoints/DeviceEndpoints.cs` (11 rutas: `/devices*`, `/tallies`, `/switcher*`, `/commands`; helpers `ExecuteSwitcherOperationAsync`, `ToSummary`).
- `src/Broadcast.Api/Endpoints/RoutingEndpoints.cs` (13 rutas: `/ports`, `/crosspoints*`, `/take`, `/lock`, `/unlock`, `/router-config*`, `/port-labels`; helper `SetOutputLockCoreAsync`).
- `src/Broadcast.Api/Endpoints/SalvoEndpoints.cs` (5 rutas: `/salvos*`; helper `ValidateSalvoRequest`).
- `src/Broadcast.Api/Endpoints/TelemetryAndAlarmEndpoints.cs` (6 rutas: `/parameters`, `/history`, `/alarms*`).
- `src/Broadcast.Api/Endpoints/TopologyEndpoints.cs` (8 rutas: `/topology`, `/topology/drc`, `/topologies*`; `internal static readonly Regex TopologySlugRegex`, `SaveTopologyCoreAsync`).
- `src/Broadcast.Api/Endpoints/TopologySignalsEndpoints.cs` (5 rutas: `/topology/live-state`, `/signals`, `/probe`, `/port-telemetry`, `/signal-state`; helpers `LoadTopologyLayoutForSignalsAsync`, `BuildSignalResolutionContextAsync`).
- `src/Broadcast.Api/Program.cs`: reemplazado `app.MapMonitoringEndpoints();` por los 7 `app.Map*Endpoints();`.
- Eliminado `src/Broadcast.Api/Endpoints/MonitoringEndpoints.cs`.
- Spec SDD: `.ai/specs/refactor-monitoring-endpoints.md` (`done`).

## Decisiones
- Reutilizar `TopologyEndpoints.TopologySlugRegex` (`internal`) en `TopologySignalsEndpoints` para evitar duplicación.
- Mantener el mismo namespace `Broadcast.Api.Endpoints` y el prefijo `app.MapGroup("/api")` en todos los módulos.

## Verificación
- `dotnet build BroadcastMonitor.sln`: 0 advertencias, 0 errores.
- `dotnet test BroadcastMonitor.sln --no-build`: 299/299 superados (0 errores, 0 omitidos). Primera corrida tuvo 1 fallo transitorio de timing en `SimulatedSwitcherDriver_SatisfiesIsp_AndExecutesPreviewProgramCut`; superado en rerun aislado (210 ms) y en suite completa posterior (42 s).
- `rg` sobre los 7 archivos: 51 rutas exactas; 0 referencias residuales a `MonitoringEndpoints`.

## Siguiente paso
- Paso 2: modularizar `web/src/styles.css`, `web/src/types/broadcast.ts` y `web/src/services/apiClient.ts` (o commit del Paso 1 si el usuario lo solicita).
