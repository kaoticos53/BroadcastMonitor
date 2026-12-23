# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-23
- **Rama / HEAD base**: `master` (`b0f89b5` — **TWIN-1** y desactivación de demos legacy commiteados; **TWIN-2** completo y verificado, pendiente de commit)
- **Estado general**: Roadmap evolución **10/10**, **VH-1..VH-3**, **Studio Lab**, **SIG-1..SIG-3**, trazado **`Sin señal`**, arranque limpio sin demos legacy y **TWIN-1..TWIN-2 (2/5)** completados.

## Última Verificación Conocida
- `dotnet build -c Release BroadcastMonitor.sln`: **0 advertencias, 0 errores** (9 proyectos).
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: **263/263 superadas** (0 fallidas, 0 omitidas).
- `npm test --prefix web`: **9/9 suites, 26/26 tests superados**.
- `npm run build --prefix web`: **exit 0**, **0 warnings de chunk > 500 kB** (`index-CbflVK32.js` = `95.22 kB`).
- Auditoría `AGENTS.md`: `OIDs=0 ApiSockets=0`.

## Cambio Reciente (TWIN-2)
- `Core` / `Contracts`: `DeviceOperationMode` (`Real` | `Simulated`), campos opcionales `SimulatedHost`/`SimulatedPort`/`SimulatorSettingsJson` en `DeviceConfiguration`, `SimulatorDaemon.cs`, `ISimulatorDaemonClient` y `IDeviceManager.SwitchModeAsync`.
- `Infrastructure`: `SimulatedEndpointAllocator` (`127.0.10.x` + puertos estándar reales), `SimulatorDaemonOptions` + `HttpSimulatorDaemonClient` (sobre `IHttpRestTransport`), columnas en `DeviceConfigurationEntity`/`AppDbContext`, y `DriverFactory` instanciando siempre el driver real sobre el endpoint efectivo.
- `Api`: migración SQLite `EnsureDeviceConfigModeColumnsExists`, orquestación automática en `DeviceManagerService`, `POST /api/config/devices/{id}/mode` (`Admin`, `CONFIG_MODE_SWITCH`) y `SimulatorBenchEndpoints` (`/api/simulators/*`, `Viewer`/`Operator`, `503` si daemon offline).
- `web/`: tipos y métodos en `apiClient.ts`; selector `Operation Mode`, campos `Real Host`/`Port` + `Simulated Bind IP`/`Port`, badge de modo y botón rápido `Switch to Real`/`Switch to Sim` en `DeviceConfigModal.tsx`.
- Tests: `DualModeOrchestratorTests.cs` (5 tests) + nuevo test en `DeviceConfigModal.test.tsx`.

## Próximos Pasos
1. Hacer commit de **TWIN-2** si el usuario lo solicita.
2. Continuar con **TWIN-3** ([twin-phase3-snmp-and-emberplus-protocol-simulators.md](specs/twin-phase3-snmp-and-emberplus-protocol-simulators.md)): `SnmpAgentSimulator` + `EmberPlusTcpSimulator`.
