# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-23
- **Rama / HEAD base**: `master` (`747fcd5` — **SIG-1** commiteado; **SIG-2** completo y verificado, pendiente de commit)
- **Estado general**: Roadmap evolución **10/10**, **VH-1..VH-3**, **Studio Lab**, **SIG-1** y **SIG-2** completados. Pendiente únicamente **SIG-3** (`PortSignalTooltip`).

## Última Verificación Conocida
- `dotnet build -c Release BroadcastMonitor.sln`: **0 advertencias, 0 errores** (9 proyectos).
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: **249/249 superadas** (0 fallidas, 0 omitidas).
- `npm test --prefix web`: **7/7 suites, 19/19 tests superados** (sin cambios en `web/` durante SIG-2).
- `npm run build --prefix web`: **exit 0**, **0 warnings de chunk > 500 kB** (`index-DcruXHLZ.js` = `81.97 kB`).
- Auditoría `AGENTS.md`: **0** OIDs SNMP literales (`1.3.6.1`), **0** sockets en `Broadcast.Api`; `profiles/*.json` UTF-8 sin BOM válidos.

## Cambio Reciente
- **SIG-2 — Vínculo Declarativo de Telemetría SNMP/Driver a Puertos**:
  - `Broadcast.Core`: `Parameter` ampliado retrocompatible (`PortIndex`, `PortDirection`, `Category`) y nuevo `PortTelemetry.cs` (`PortTechnicalMetric`, `PortTechnicalSnapshot`, `PortTechnicalSnapshotBuilder` con herencia aguas arriba y `RS-422` sin `Bnc`).
  - `Broadcast.Protocols/Snmp` + `profiles/`: `SnmpMetricDefinition` y `SnmpProfileMapper` soportan `portIndex`, `portDirection`, `portIndexOffset` y `category` (`switch-ifmib.json` anotado + nuevo `lab-sdi-sfp-probe.json` en rama RFC 5612 `32473`).
  - `Broadcast.Drivers`: etiquetados con `PortIndex`/`PortDirection`/`Category` los parámetros de `SimulatedSignalSourceDriver`, `HyperDeckDriver`, `VideohubDriver` y `SimulatedVideohubDriver`.
  - `Broadcast.Api`: `GET /api/topology/{topologyId}/port-telemetry` (`Viewer`, 0 sockets en API, carga también `stateStore.GetParameters(node.DeviceId)` para nodos sin driver activo).

## Próximos Pasos Candidatos
1. Hacer commit de **SIG-2** y continuar con **SIG-3** (`.ai/specs/sig-phase3-port-technical-hover-popover.md`).
