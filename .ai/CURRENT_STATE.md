# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-23
- **Rama / HEAD base**: `master` (`b05c80b` — **TWIN-2** commiteado; **TWIN-3** completo y verificado, pendiente de commit)
- **Estado general**: Roadmap evolución **10/10**, **VH-1..VH-3**, **Studio Lab**, **SIG-1..SIG-3**, trazado **`Sin señal`**, arranque limpio sin demos legacy y **TWIN-1..TWIN-3 (3/5)** completados.

## Última Verificación Conocida
- `dotnet build -c Release BroadcastMonitor.sln`: **0 advertencias, 0 errores** (9 proyectos).
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: **269/269 superadas** (0 fallidas, 0 omitidas).
- `npm test --prefix web`: **9/9 suites, 26/26 tests superados** (sin cambios de frontend desde `b05c80b`).
- `npm run build --prefix web`: **exit 0**, **0 warnings de chunk > 500 kB** (sin cambios de frontend desde `b05c80b`).
- Auditoría `AGENTS.md`: `OIDs=0 ApiSockets=0` (verificado en `src/` y `tools/`).

## Cambio Reciente (TWIN-3)
- `tools/Broadcast.Simulators`:
  - Añadida referencia `Lextm.SharpSnmpLib` `12.5.11` y copia de `profiles/*.json`.
  - Nuevo `SnmpAgentSimulator.cs` (SNMPv2c `GET`/`GETNEXT`/`GETBULK` + `TrapV2Message` reales, dirigido exclusivamente por `SnmpProfileParser`, 0 OIDs literales en `.cs`, `set_metric`/`send_trap`, `WireLog` y `FaultInjector`).
  - Nuevo `EmberPlusTcpSimulator.cs` (TCP 9000, `S101Codec`/`GlowCodec`, `KeepAlive`, `GetDirectory`, push `set_parameter`, `WireLog` y `FaultInjector`).
  - Integrados en `SimulatorProfileModels.cs`, `SimulatorHostManager.cs` y `Program.cs` (`--protocol snmp|emberplus`).
- `src/Broadcast.Infrastructure/Runtime/SimulatedEndpointAllocator.cs`: mapeo de `profilePath`/`community` para `"Snmp"`.
- Tests: `tests/Broadcast.Tests/SnmpAndEmberPlusSimulatorTests.cs` (6 tests E2E contra drivers y transportes reales).

## Próximos Pasos
1. Hacer commit de **TWIN-3** si el usuario lo solicita.
2. Continuar con **TWIN-4** ([twin-phase4-simulator-bench-ui-and-virtual-frontpanels.md](specs/twin-phase4-simulator-bench-ui-and-virtual-frontpanels.md)): UI **`Simulator Bench`** + *front-panels* visuales (`TslUmd`, `Videohub`, `HyperDeck`, `SnmpAgent`, `NmosEmber`).
