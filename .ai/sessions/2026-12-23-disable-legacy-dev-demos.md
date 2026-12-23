# Sesión 2026-12-23 — Desactivar demos legacy en Development

## Objetivo
Desactivar por defecto los equipos demo hardcodeados (`sim-router-1` / `Demo Videohub 8x8` y `sim-server-1` / `Demo Playout Server`) en `Broadcast.Api` y limpiar automáticamente restos huérfanos en SQLite al arrancar, preservando cualquier equipo gestionado en `DeviceConfigurations`.

## Cambios clave
- `src/Broadcast.Api/Program.cs`:
  - `simulationEnabled` usa `builder.Configuration.GetValue("Simulation:Enabled", false)` (antes `true`).
  - Scope de arranque pasado a `await using` y llamada a `CleanupRetiredDemoDevicesAsync` cuando `!simulationEnabled`.
  - Elimina `sim-router-1`, `sim-server-1` y `sim-source-1` (si no figuran en `DeviceConfigurations`) de `devices`, `alarms`, `PortLabels` y de los nodos/aristas de `TopologyLayouts`.
- `tests/Broadcast.Tests/ApiIntegrationTests.cs`:
  - Añadido `DefaultSimulationApiFactory` (sin `Simulation:Enabled`) y pruebas TDD de no-arranque y de limpieza selectiva preservando IDs gestionados.
- `tests/Broadcast.Tests/SecurityAndAuditTests.cs`:
  - Añadido `builder.UseSetting("Simulation:Enabled", "true")` en `AuthEnabledApiFactory` (antes dependía del default `true` porque `ConfigureAppConfiguration` se aplica tras evaluar el top-level de `Program.cs`).
- `.ai/MEMORY.md` y `.ai/CURRENT_STATE.md`: actualizados (`ADR-05` + estado verificado).

## Decisiones
- No se modificó `DevelopmentSimulationHostedService`: sigue funcionando como opt-in (`Simulation:Enabled=true`) para pruebas de integración.
- La limpieza respeta `DeviceConfigurations` para no borrar nunca un equipo creado explícitamente por el usuario con el mismo ID.

## Verificación
- TDD Red: `DefaultDevelopmentConfiguration` falló (2/2) con el default `true`.
- `dotnet build -c Release BroadcastMonitor.sln`: 0 advertencias, 0 errores.
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: 253/253 superadas (0 fallidas, 0 omitidas).
- Auditoría `AGENTS.md`: `OIDs=0 ApiSockets=0`.

## Siguiente paso
Reiniciar la aplicación con `.\run.ps1 -Stop` y `.\run.ps1` para aplicar la limpieza sobre `src/Broadcast.Api/broadcast_monitor.db`.
