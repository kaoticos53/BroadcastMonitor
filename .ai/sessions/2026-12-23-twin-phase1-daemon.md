# Sesión 2026-12-23 — TWIN-1: Daemon dinámico, Wire Log y loopback

## Objetivo
Implementar `.ai/specs/twin-phase1-daemon-lifecycle-wirelog-and-loopback.md` (TWIN-1 de 5) siguiendo SDD + TDD y `AGENTS.md`, sin cambios en `src/Broadcast.*` ni `web/`.

## Cambios clave
- `tools/Broadcast.Simulators/ProtocolWireLog.cs`: buffer acotado *thread-safe* (200 entradas, `seq` monotónico, previews ASCII/HEX).
- `tools/Broadcast.Simulators/FaultInjector.cs`: añadidos `ForceNak`, `TimeoutNoAck`, `PacketLossPercent`, `ClearRuntimeFaults`, `ShouldDropPacket` y `GetSnapshot`.
- `tools/Broadcast.Simulators/{VideohubTcp,Swp08Tcp,TslUmd,HyperDeckTcp,NmosHttp}Simulator.cs`: instrumentación `WireLog` (`RX`/`TX`/`FAULT`/`SYS`), `BindAddress`, `GetStateSnapshot()` y acciones de panel frontal.
- `tools/Broadcast.Simulators/SimulatorHostManager.cs`: `ConcurrentDictionary`, `CreateEmpty()`, CRUD en caliente con detección de colisión IP:puerto (`409 Conflict`), `ExecuteActionAsync` y nuevos métodos de fallos.
- `tools/Broadcast.Simulators/SimulatorControlHttpServer.cs`: rutas `/control/instances`, `DELETE /control/instances/{id}`, `GET/DELETE /wire-log`, `GET /state`, `POST /action`, `NoDelay`, respuesta HTTP en un solo buffer y compatibilidad con `/control/status` y `/control/faults`.
- `tools/Broadcast.Simulators/Program.cs`: flag `--daemon --control-port 8099`.
- `run.ps1`: build previo para evitar locks MSBuild, arranque/parada de `simPid`.
- `scripts/lab-net.ps1`: helper opcional Windows para IPs secundarias LAN (`-List`/`-Add`/`-Remove`).
- `tests/Broadcast.Tests/SimulatorDaemonTests.cs`: 5 pruebas TDD cubriendo `ProtocolWireLog`, bind paralelo `127.0.10.x`, `force_nak`/`timeout_no_ack`/`packet_loss`, acciones frontales y compatibilidad legacy.

## Decisiones
- Se mantuvo `TslUmdSimulator` con `FAULT` en `WireLog` para errores de socket, datagramas malformados o datagramas con 0 mensajes decodificados; se limpiaron logs `SYS` de arranque/parada.
- En `SimulatorDaemonTests.cs` el `UdpClient` emisor permanece vivo durante `SendAsync` + `WaitUntilAsync`, junto con `Task.Run` en `TslUmdSimulator` y `NoDelay` en el servidor de control.

## Verificación
- TDD Red: fallo de compilación esperado antes de implementar `ProtocolWireLog` / `CreateEmpty`.
- `SimulatorDaemonTests`: 3/3 ejecuciones seguidas en verde (5/5).
- `dotnet build -c Release BroadcastMonitor.sln`: 0 advertencias, 0 errores.
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: 258/258 superadas (0 fallidas, 0 omitidas).
- Auditoría `AGENTS.md`: `OIDs=0 ApiSockets=0 PsErrors=0`.

## Siguiente paso
Continuar con **TWIN-2** (`.ai/specs/twin-phase2-dual-mode-device-config-and-orchestrator.md`) o **TWIN-3** (`SnmpAgentSimulator` + `EmberPlusTcpSimulator`).
