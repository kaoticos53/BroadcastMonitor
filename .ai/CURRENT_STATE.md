# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-23
- **Rama / HEAD base**: `master` (`5e272f3` — **TWIN-3** commiteado; **TWIN-4** completo y verificado, pendiente de commit)
- **Estado general**: Roadmap evolución **10/10**, **VH-1..VH-3**, **Studio Lab**, **SIG-1..SIG-3**, trazado **`Sin señal`**, arranque limpio sin demos legacy y **TWIN-1..TWIN-4 (4/5)** completados.

## Última Verificación Conocida
- `dotnet build -c Release BroadcastMonitor.sln`: **0 advertencias, 0 errores** (sin cambios backend desde `5e272f3`).
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: **269/269 superadas** (sin cambios backend desde `5e272f3`).
- `npm test --prefix web`: **10/10 suites, 32/32 tests superados** (incluye `SimulatorBench.test.tsx`).
- `npm run build --prefix web`: **exit 0**, **0 warnings de chunk > 500 kB** (`SimulatorBenchView` = `23.04 kB`, `index` = `96.48 kB`).
- Auditoría `AGENTS.md`: `BackendDiffCount=0` en TWIN-4; `OIDs=0 ApiSockets=0`.

## Cambio Reciente (TWIN-4)
- Nuevos componentes bajo `web/src/components/simulators/`:
  - `SimulatorBenchView.tsx` (lazy, polling incremental con pausa en pestaña oculta, pop-out `?view=simulators[&device=<id>]`, banner cuando daemon está offline).
  - `ProtocolWireLogPanel.tsx` (filtros `ALL`/`RX`/`TX`/`FAULT`/`SYS`, búsqueda, pausa, clear con RBAC).
  - `SimulatorFaultBar.tsx` (`Drop Socket`/`Resume`, `Force NAK`, `Timeout (No ACK)`, slider de latencia, `Packet Loss %`, `Clear All`).
  - *Front-panels*: `TslUmdFrontPanel.tsx`, `VideohubFrontPanel.tsx`, `HyperDeckFrontPanel.tsx`, `SnmpAgentFrontPanel.tsx` y `NmosEmberFrontPanel.tsx` (`Nmos`/`EmberPlus`/`Swp08`).
- Integración en `App.tsx`, `DeviceConfigModal.tsx` (`Bench`), `TopologyView.tsx`, `TopologyInspector.tsx` (`Open in Simulator Bench`) y `styles.css`.
- Tests: `web/src/components/simulators/SimulatorBench.test.tsx` (6 tests).

## Próximos Pasos
1. Hacer commit de **TWIN-4** si el usuario lo solicita.
2. Ejecutar **TWIN-5** ([twin-phase5-catalog-parity-hybrid-workflows-and-legacy-cleanup.md](specs/twin-phase5-catalog-parity-hybrid-workflows-and-legacy-cleanup.md)) para cerrar el roadmap 5/5.
