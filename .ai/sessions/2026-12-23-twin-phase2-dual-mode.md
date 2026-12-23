# Sesión 2026-12-23 — TWIN-2: Modo dual `Real`/`Simulated` y orquestación

## Objetivo
Hacer commits atómicos del trabajo previo (`6e17d64`, `b0f89b5`) e implementar `.ai/specs/twin-phase2-dual-mode-device-config-and-orchestrator.md` (TWIN-2 de 5) con SDD + TDD.

## Cambios clave
- Commits previos en `master`:
  - `6e17d64` `fix(api): disable legacy hardcoded dev demos by default and clean up retired rows`
  - `b0f89b5` `feat(simulators): implement TWIN-1 dynamic daemon, wire log, and loopback binding`
- **TWIN-2**:
  - `src/Broadcast.Core/{DeviceConfiguration.cs,SimulatorDaemon.cs}`: `DeviceOperationMode`, campos `Simulated*` y records DTO puros.
  - `src/Broadcast.Contracts/{ISimulatorDaemonClient.cs,IDeviceManager.cs}`: contrato segregado de daemon y `SwitchModeAsync`.
  - `src/Broadcast.Infrastructure/`: `SimulatedEndpointAllocator`, `SimulatorDaemonOptions`, `HttpSimulatorDaemonClient` (sobre `IHttpRestTransport`), `DriverFactory` usando siempre el **driver real** contra el endpoint efectivo, y columnas nuevas en `DeviceConfigurationEntity`/`AppDbContext`.
  - `src/Broadcast.Api/`: migración SQLite `EnsureDeviceConfigModeColumnsExists`, orquestación de daemon en `DeviceManagerService`, `POST /api/config/devices/{id}/mode`, y `SimulatorBenchEndpoints.cs` (`/api/simulators/*` con RBAC, `AuditLogs` y `503` cuando el daemon está offline).
  - `web/src/`: tipos en `broadcast.ts`, métodos en `apiClient.ts` y modo dual + botón rápido en `DeviceConfigModal.tsx`.
  - Tests: `tests/Broadcast.Tests/DualModeOrchestratorTests.cs` (5 tests) y ampliación de `DeviceConfigModal.test.tsx`.

## Decisiones y Fixes
- `SimulatorBenchEndpoints` parsea cuerpos JSON dinámicos mediante `ReadJsonBodyAsync` (`JsonDocument.ParseAsync`) y valida `ValueKind == JsonValueKind.Number` antes de `TryGetInt32` (evita `InvalidOperationException` ante `null`).
- `DriverFactory` nunca crea un driver fake cuando el equipo es de protocolo real en modo `Simulated`: apunta el driver real al simulador sidecar.

## Verificación
- `dotnet build -c Release BroadcastMonitor.sln`: 0 advertencias, 0 errores.
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: 263/263 superadas (0 fallidas, 0 omitidas).
- `npm test --prefix web`: 9/9 suites, 26/26 tests superados.
- `npm run build --prefix web`: exit 0, `index-CbflVK32.js` = `95.22 kB`, 0 warnings > 500 kB.
- Auditoría `AGENTS.md`: `OIDs=0 ApiSockets=0`.

## Siguiente paso
Continuar con **TWIN-3** (`SnmpAgentSimulator` + `EmberPlusTcpSimulator`).
