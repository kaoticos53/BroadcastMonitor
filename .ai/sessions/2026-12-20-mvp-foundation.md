# Sesión 2026-12-20 — Fundación del MVP BroadcastMonitor

## Objetivo
Construir el MVP completo de BroadcastMonitor (fases 0–5), portar Blackmagic Videohub, añadir monitorización SNMP genérica declarativa, habilitar simulación dev y crear `run.ps1`.

## Cambios Clave
- `58aab03`: `AGENTS.md`, `SPEC_CORE.md`, `.gitignore`, solución de 7 proyectos + `Broadcast.Core`, `Broadcast.Contracts`, `InMemoryEventBus`, `PollingScheduler` y tests base.
- `59acdfd`: `ExponentialBackoffPolicy`, transportes TCP/UDP/Serial/SNMP, `VideohubCodec` y perfiles SNMP (`generic-mib2.json`).
- `0d4aaed`: `VideohubDriver`, `SnmpDeviceDriver`, `SnmpProfileLoader`, EF Core SQLite y fakes en `Broadcast.Tests`.
- `d72a8b8`: `Broadcast.Api` (Minimal APIs + SignalR `MonitoringHub` + `EventBusBridgeService`) y tests de integración.
- `45c597c`: frontend React + TypeScript + Vite en `web/` con `@microsoft/signalr`.
- `7722514`: paridad Videohub (`MAX_IN_FLIGHT=4`, `ACK_TIMEOUT=2s`, flush, `RouteMultipleAsync`, eventos de estado/lock).
- `9a1dd57`: `IPollingScheduler`, esquema `metrics`, `SnmpGenericDriver` y `profiles/windows-lhm.json`.
- `85c7c85`: endpoints `/take` y `/ack`, `SimulatedRouterDriver` y `SimulatedTelemetryDriver` en `Development`.
- `a9331f5`: script `run.ps1` (`-stop`) y exclusión de logs/estado en `.gitignore`.

## Decisiones
- Ver ADRs 01–05 en `.ai/MEMORY.md`.
- Se añadió sistema de memoria `.ai/` y flujo SDD + TDD en `AGENTS.md` para optimizar contexto/tokens entre sesiones.

## Verificación
- `dotnet build BroadcastMonitor.sln`: 0 advertencias, 0 errores.
- `dotnet test BroadcastMonitor.sln --no-build`: 49/49 superadas.
- `npm run build --prefix web`: OK.
- `.\run.ps1` y `.\run.ps1 -stop`: ciclo end-to-end verificado.

## Siguiente Paso
Adoptar flujo SDD (`.ai/specs/`) + TDD para la siguiente funcionalidad (p. ej. activación dinámica de drivers reales desde la API).
