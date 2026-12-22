# Sesión 2026-12-22 — Broadcast Lab Fase 2 (Superficies Virtuales)

## Objetivo
Implementar `.ai/specs/lab-phase2-virtual-hardware-surfaces.md` siguiendo SDD, TDD y `AGENTS.md`: capacidad segregada `ISwitcherControl`, driver `SimulatedSwitcherDriver`, puente opcional `SwitcherTallyBridgeService` hacia `ITallyDisplay`, endpoints `/api/devices/{id}/switcher*`, SignalR `SwitcherStateChanged` y pestaña **`Virtual Studio`** en `web/`.

## Cambios Clave
- **Dominio/Contratos (`Broadcast.Core` + `Broadcast.Contracts`)**: `Switcher.cs` (`SwitcherBus`, `SwitcherTransitionType`, `SwitcherSource`, `SwitcherState`), `ISwitcherControl.cs`, `SwitcherStateChangedEvent.cs` y `GetSwitcherState` en `IMonitoringStateStore`.
- **Drivers (`Broadcast.Drivers`)**: `Simulation/SimulatedSwitcherDriver.cs` (solo `IDeviceDriver` + `ISwitcherControl`, ISP estricto, 8 fuentes configurables por `Metadata`).
- **Infraestructura / Catálogo**: `SwitcherControl` en `InMemoryDeviceRegistry`, caché en `InMemoryMonitoringStateStore`, registro `"SimulatedSwitcher"` en `DriverFactory`, ficha `catalog/virtual-vision-mixer.json`.
- **API / SignalR (`Broadcast.Api`)**: `MonitoringHubEvents.SwitcherStateChanged`, `EventBusBridgeService`, `SwitcherTallyBridgeService` (suscripción síncrona en `StartAsync`), `SelectSwitcherSourceRequest`, endpoints `/api/devices/{id}/switcher{,/preview,/program,/cut}` con RBAC y `AuditLogs`. **0 cambios** en `Transports`/`Protocols`.
- **Frontend (`web/`)**: tipos/API/SignalR, `VirtualButtonPanel.tsx`, `MultiviewerWallPanel.tsx` (4×2 / 4×4 + fallback mixer/router), `VirtualSwitcherPanel.tsx`, `VirtualStudioView.tsx`, pestaña `Virtual Studio` en `App.tsx`, `DeviceConfigModal.tsx` y estilos hardware en `styles.css`.
- **Tests (`tests/Broadcast.Tests`)**: `VirtualHardwareSurfacesTests.cs` (ISP, ciclo PGM/PVW/CUT, puente Tally, API, SignalR `SwitcherStateChanged`, auditoría y RBAC).

## Verificación
- `dotnet build -c Release BroadcastMonitor.sln`: **0 advertencias, 0 errores**.
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: **159/159 superadas** (0 fallidas, 0 omitidas).
- `npm run build --prefix web`: **exit 0** (`tsc -b && vite build`).
- Auditoría `AGENTS.md`: **0** OIDs SNMP literales, **0** sockets/`ITransport` en `Broadcast.Api`.

## Siguiente Paso
Continuar con **Fase 3** (`.ai/specs/lab-phase3-signal-essence-and-probe.md`) o reiniciar `Broadcast.Api` para probar las nuevas vistas en vivo.
