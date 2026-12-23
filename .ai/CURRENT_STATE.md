# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-23
- **Rama / HEAD base**: `master` (`7a63d41`; cambios sin commit: desactivación de demos legacy + **TWIN-1** completo y verificado)
- **Estado general**: Roadmap evolución **10/10**, **VH-1..VH-3**, **Studio Lab**, **SIG-1..SIG-3**, trazado **`Sin señal`**, arranque limpio sin demos legacy y **TWIN-1 (1/5)** completados.

## Última Verificación Conocida
- `dotnet build -c Release BroadcastMonitor.sln`: **0 advertencias, 0 errores** (9 proyectos).
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: **258/258 superadas** (0 fallidas, 0 omitidas).
- `npm test --prefix web`: **9/9 suites, 25/25 tests superados** (sin cambios de frontend desde `7a63d41`).
- `npm run build --prefix web`: **exit 0**, **0 warnings de chunk > 500 kB** (sin cambios de frontend).
- Auditoría `AGENTS.md`: `OIDs=0 ApiSockets=0 PsErrors=0` (`run.ps1`, `scripts/lab-net.ps1`).

## Cambio Reciente (TWIN-1)
- `tools/Broadcast.Simulators`:
  - `ProtocolWireLog.cs` (buffer circular 200 entradas, `seq` monotónico, preview ASCII/HEX).
  - `FaultInjector.cs` ampliado con `ForceNak`, `TimeoutNoAck`, `PacketLossPercent`, `ClearRuntimeFaults` y `ShouldDropPacket`.
  - Instrumentados los 5 simuladores (`Videohub`, `Swp08`, `TslUmd`, `HyperDeck`, `Nmos`) con `WireLog`, `BindAddress`, `GetStateSnapshot()` y acciones frontales; `TslUmdSimulator` lanza bucle UDP vía `Task.Run` y registra errores/0-decodificados en `WireLog`.
  - `SimulatorHostManager.cs` (`ConcurrentDictionary`, `CreateEmpty`, CRUD dinámico con `409 Conflict` ante colisión IP:puerto, `ExecuteActionAsync`) y `SimulatorControlHttpServer.cs` (`POST /control/instances`, `DELETE /control/instances/{id}`, `GET/DELETE /wire-log`, `GET /state`, `POST /action`, `NoDelay`, respuesta en 1 buffer).
  - `Program.cs` soporta `--daemon --control-port 8099`.
- Scripts: `run.ps1` compila y gestiona `simPid` (arranque y `-Stop`); nuevo `scripts/lab-net.ps1` (`-List`/`-Add`/`-Remove` IPs secundarias LAN en Windows).
- Tests: `tests/Broadcast.Tests/SimulatorDaemonTests.cs` (5 tests; 3/3 ejecuciones seguidas limpias).

## Próximos Pasos
1. Implementar **TWIN-2** ([twin-phase2-dual-mode-device-config-and-orchestrator.md](specs/twin-phase2-dual-mode-device-config-and-orchestrator.md)): modo dual `Real` / `Simulated`, `ISimulatorDaemonClient` y hot-swap en `DeviceManagerService`.
2. (Opcional) Ejecutar **TWIN-3** en paralelo tras TWIN-1 (`SnmpAgentSimulator` + `EmberPlusTcpSimulator`).
