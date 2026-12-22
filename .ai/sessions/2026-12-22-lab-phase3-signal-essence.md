# Sesión 2026-12-22 — Broadcast Lab Fase 3 (*Signal Essence* y *Signal Probe*)

## Objetivo
Implementar `.ai/specs/lab-phase3-signal-essence-and-probe.md` siguiendo SDD, TDD y `AGENTS.md`: propagación de metadatos de señal viva (*Signal Essence*), capacidad segregada `ISignalSourceProvider`, `SimulatedSignalSourceDriver` con alarmas `SIGNAL_LOS`/`SYNC_LOST`, endpoints `/signals`, `/probe` y `/signal-state`, SignalR `SignalEssenceChanged`, tarjeta *Signal Probe* y overlays en `MultiviewerWallPanel`.

## Cambios Clave
- **Dominio/Contratos (`Broadcast.Core` + `Broadcast.Contracts`)**: `SignalEssence.cs` (`SignalPresence`, `SignalEssence`, `SignalProbeResult`, `SignalEssenceResolver`), `ISignalSourceProvider.cs`, `SignalEssenceChangedEvent.cs`, `GetSignalEssences`/`GetAllSignalEssences` en `IMonitoringStateStore`.
- **Drivers/Infraestructura**: `Simulation/SimulatedSignalSourceDriver.cs` (`IDeviceDriver`, `ISignalSourceProvider`, `ITelemetryProvider`, `IAlarmSource`), registro `"SimulatedSignalSource"` en `DriverFactory`, capacidad `"SignalSourceProvider"` en `InMemoryDeviceRegistry`, caché en `InMemoryMonitoringStateStore`.
- **API/SignalR (`Broadcast.Api`)**: `MonitoringHubEvents.SignalEssenceChanged`, `EventBusBridgeService`, `SetSignalStateRequest`, endpoints `GET /api/topology/{id}/signals`, `GET /api/topology/{id}/probe`, `POST /api/devices/{id}/signal-state` con RBAC y `AuditLogs` (`SIGNAL_STATE_SET`). **0 cambios** en `Transports`/`Protocols`.
- **Frontend (`web/`)**: tipos/API/SignalR, `DeviceConfigModal.tsx`, tarjeta *Signal Probe* + botones `Live`/`Bars`/`Black`/`LOS` en `TopologyInspector.tsx`, tags de presencia en aristas en `TopologyView.tsx`, chips `NO SIGNAL`/formato en `MultiviewerWallPanel.tsx`, cableado en `VirtualStudioView.tsx`/`App.tsx` y estilos en `styles.css`.
- **Tests (`tests/Broadcast.Tests`)**: `SignalEssenceResolverTests.cs` (4 tests puros) y `SignalProbeApiTests.cs` (ISP, alarmas LOS/SYNC, `/signals`, `/probe`, `/signal-state`, SignalR, auditoría y RBAC).

## Verificación
- `dotnet build -c Release BroadcastMonitor.sln`: **0 advertencias, 0 errores**.
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: **165/165 superadas** (0 fallidas, 0 omitidas).
- `npm run build --prefix web`: **exit 0** (`tsc -b && vite build`).
- Auditoría `AGENTS.md`: **0** OIDs SNMP literales, **0** sockets/`ITransport` en `Broadcast.Api`.

## Siguiente Paso
Continuar con **Fase 4** (`.ai/specs/lab-phase4-studio-lab-orchestrator.md`) para escenarios completos en 1 clic e inyección de fallos desde la UI.
