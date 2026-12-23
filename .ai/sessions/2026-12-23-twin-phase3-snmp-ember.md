# Sesión 2026-12-23 — TWIN-3: Simuladores SNMPv2c y Ember+ (`S101`/`Glow`)

## Objetivo
Hacer commit de **TWIN-2** (`b05c80b`) e implementar `.ai/specs/twin-phase3-snmp-and-emberplus-protocol-simulators.md` (TWIN-3 de 5) siguiendo SDD + TDD y `AGENTS.md`.

## Cambios clave
- Commit previo: `b05c80b` `feat(api,web): implement TWIN-2 dual-mode Real/Simulated orchestration and config UI`.
- **TWIN-3**:
  - `tools/Broadcast.Simulators/Broadcast.Simulators.csproj`: `Lextm.SharpSnmpLib` `12.5.11` y copia de `profiles/*.json`.
  - `tools/Broadcast.Simulators/Profiles/SimulatorProfileModels.cs`: añadidos `Snmp`, `EmberPlus`, `SnmpProfileOptions`, `EmberPlusParameterSeed`, `EmberPlusProfileOptions`.
  - `tools/Broadcast.Simulators/SnmpAgentSimulator.cs`: agente SNMPv2c (`GET`/`GETNEXT`/`GETBULK`) + emisor `TrapV2Message` dirigido por `/profiles/*.json` (0 OIDs en `.cs`), con `set_metric`, `send_trap`, `WireLog` y `FaultInjector`.
  - `tools/Broadcast.Simulators/EmberPlusTcpSimulator.cs`: servidor TCP `S101`/`Glow` (`KeepAlive`, `GetDirectory`, push `set_parameter`, `WireLog`, `FaultInjector`).
  - `tools/Broadcast.Simulators/{SimulatorHostManager,Program}.cs`: registro, `/state`, `/action` y flags `--protocol snmp|emberplus`.
  - `src/Broadcast.Infrastructure/Runtime/SimulatedEndpointAllocator.cs`: opciones `profilePath`/`community` para aprovisionamiento `"Snmp"`.
  - `tests/Broadcast.Tests/SnmpAndEmberPlusSimulatorTests.cs`: 6 tests E2E contra `SnmpGenericDriver`, `SnmpTrapTransport`, `EmberPlusDriver` y `SimulatorControlHttpServer`.

## Decisiones
- Orden numérico estricto de OID en `SnmpAgentSimulator` para soportar tablas `walk` (`GETNEXT`/`GETBULK`) correctamente.
- `TryGetScalar` en `SimulatorHostManager` permite pasar números, booleanos y cadenas desde `POST /action` a `set_metric` y `set_parameter`.

## Verificación
- TDD Red: fallo de compilación esperado antes de crear `SnmpAgentSimulator`/`EmberPlusTcpSimulator`.
- `dotnet build -c Release BroadcastMonitor.sln`: 0 advertencias, 0 errores.
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: 269/269 superadas (0 fallidas, 0 omitidas).
- Auditoría `AGENTS.md`: `OIDs=0 ApiSockets=0` en `src/` y `tools/`.

## Siguiente paso
Continuar con **TWIN-4** (`Simulator Bench` UI y *front-panels* visuales en `web/`).
