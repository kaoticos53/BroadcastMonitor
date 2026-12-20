# Sesión 2026-12-20 — Simulador TCP Videohub y Reconexión

## Objetivo
Validar el ciclo real de conexión TCP, conmutación (`TakeAsync`), caída de socket, alarma `CONNECTION_LOST`, reconexión automática y difusión multi-cliente mediante un simulador local en `tools/Broadcast.Simulators`.

## Cambios Clave
- Spec SDD: `.ai/specs/videohub-tcp-simulator-reconnect.md` (`done`).
- `tools/Broadcast.Simulators`: nuevo proyecto de consola añadido a `BroadcastMonitor.sln` (`VideohubTcpSimulator.cs` + `Program.cs`, puerto `9990` o `--port`, teclas `[D]`, `[R]`, `[S]`, `[Q]`).
- `Broadcast.Contracts`: añadido `IRouterControl.TakeAsync(...)` (delegando por defecto en `RouteAsync`).
- `Broadcast.Drivers`: actualizado `VideohubDriver` con `TakeAsync`, `reconnectDelay` configurable, tolerancia a `TimeoutException` en lectura ociosa, emisión de `AlarmRaisedEvent` / `AlarmClearedEvent` (`CONNECTION_LOST`) y bucle de reconexión automática.
- `tests/Broadcast.Tests`: añadido `VideohubTcpSimulatorIntegrationTests` (TDD Red → Green) cubriendo `TakeAsync` + caída + reconexión + broadcast multi-cliente.

## Decisiones
- Ver ADR-07 en `.ai/MEMORY.md`.

## Verificación
- `dotnet build BroadcastMonitor.sln`: 0 advertencias, 0 errores.
- `dotnet test BroadcastMonitor.sln --no-build`: 60/60 superadas (0 fallidas, 0 omitidas).

## Siguiente Paso
Hacer commit de los cambios si el usuario lo confirma.
