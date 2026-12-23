# Sesión 2026-12-23 — TWIN-4: UI `Simulator Bench` y *Front-Panels* visuales

## Objetivo
Hacer commit de **TWIN-3** (`5e272f3`) e implementar `.ai/specs/twin-phase4-simulator-bench-ui-and-virtual-frontpanels.md` (TWIN-4 de 5, solo `web/`) con SDD + TDD.

## Cambios clave
- Commit previo: `5e272f3` `feat(simulators): implement TWIN-3 declarative SNMPv2c Agent and Ember+ TCP simulators`.
- **TWIN-4** (`web/` únicamente, `BackendDiffCount=0`):
  - `web/src/components/simulators/SimulatorBenchView.tsx`: vista `React.lazy` con polling incremental, soporte pop-out `?view=simulators[&device=<id>]` y aviso cuando el daemon está offline.
  - `web/src/components/simulators/ProtocolWireLogPanel.tsx`: consola `RX`/`TX`/`FAULT`/`SYS` con filtro, búsqueda, pausa y limpieza (`canOperate`).
  - `web/src/components/simulators/SimulatorFaultBar.tsx`: `Drop Socket`/`Resume`, `Force NAK`, `Timeout (No ACK)`, slider latencia, `Packet Loss %` y `Clear All`.
  - Front-panels: `TslUmdFrontPanel.tsx`, `VideohubFrontPanel.tsx`, `HyperDeckFrontPanel.tsx`, `SnmpAgentFrontPanel.tsx` y `NmosEmberFrontPanel.tsx`.
  - Integración en `App.tsx`, `DeviceConfigModal.tsx`, `TopologyView.tsx`, `TopologyInspector.tsx` y `styles.css`.
  - Tests TDD: `web/src/components/simulators/SimulatorBench.test.tsx` (6 tests).

## Decisiones
- Se mantiene `SimulatorBenchView` en su propio chunk diferido (`23.04 kB`) respetando el presupuesto de 500 kB de Rollup.
- Todos los controles mutantes quedan deshabilitados cuando el rol efectivo es `Viewer`.

## Verificación
- TDD Red: fallo de resolución de módulos antes de crear los componentes.
- `npm test --prefix web`: 10/10 suites, 32/32 tests superados.
- `npm run build --prefix web`: exit 0, 0 warnings > 500 kB (`SimulatorBenchView` = `23.04 kB`, `index` = `96.48 kB`).
- `git diff --name-only src/ tools/`: vacío (`BackendDiffCount=0`).

## Siguiente paso
Continuar con **TWIN-5** (paridad de catálogo, switch global de planta, ocultación de *fakes* legados y test E2E de swap `Simulated` → `Real`).
