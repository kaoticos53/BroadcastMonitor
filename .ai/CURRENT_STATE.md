# CURRENT_STATE.md

- **Última actualización**: 2026-12-25
- **Base en Git**: commit `8248a0d` (`master`) + Paso 1 de refactorización sin commitear.

## Completado recientemente
- **Paso 1 — Split de `MonitoringEndpoints.cs` (`Broadcast.Api`)**:
  - Eliminado `src/Broadcast.Api/Endpoints/MonitoringEndpoints.cs` (2.295 líneas, 51 rutas).
  - Creados 7 módulos por dominio en `src/Broadcast.Api/Endpoints/`: `SystemEndpoints.cs`, `DeviceEndpoints.cs`, `RoutingEndpoints.cs`, `SalvoEndpoints.cs`, `TelemetryAndAlarmEndpoints.cs`, `TopologyEndpoints.cs` y `TopologySignalsEndpoints.cs`.
  - Actualizado `src/Broadcast.Api/Program.cs` para mapear los 7 grupos de endpoints.
  - Spec cerrada: `.ai/specs/refactor-monitoring-endpoints.md`.
- **Base previa en `8248a0d`**: Custom Panels Studio, `RouterMini` (via `RouterMatrixPanel`), `DataTable` personalizable, Operaciones colapsable/reordenable, productividad de editor Canvas y pack de 9 widgets MCR/Infraestructura.

## Siguiente paso
- Paso 2 del plan de reorganización: modularizar `web/src/styles.css`, `web/src/types/broadcast.ts` y `web/src/services/apiClient.ts` (cuando el usuario lo indique).

## Verificación reciente
- `dotnet build BroadcastMonitor.sln`: 0 advertencias, 0 errores (salida 0).
- `dotnet test BroadcastMonitor.sln --no-build`: 299/299 superados, 0 errores, 0 omitidos (salida 0).
  - Nota: en la primera corrida falló 1 vez por timing `SimulatedSwitcherDriver_SatisfiesIsp_AndExecutesPreviewProgramCut` (`Task.Delay(100)` bajo carga); pasó en re-ejecución aislada y en la suite completa posterior.
- Rutas verificadas con `rg`: 51/51 rutas `api.Map(Get|Post|Put|Delete)` presentes en los 7 nuevos archivos.
