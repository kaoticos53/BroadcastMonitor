# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-22
- **Rama / HEAD base**: `master` (sobre `8fd59fc` — **Broadcast Lab Fases 1–4** commiteadas; **Roadmap Videohub VH-1, VH-2 y VH-3** completos pendientes de commit)
- **Estado general**: Las **6 fases** base, **Signal Flow Topology**, las **4 fases de Broadcast Studio Lab** y el **Roadmap Videohub completo (VH-1 + VH-2 + VH-3)** están **completos y verificados**.

## Última Verificación Conocida
- `dotnet build -c Release BroadcastMonitor.sln`: **0 advertencias, 0 errores** (9 proyectos). *Nota: `bin/Debug` bloqueado por instancia externa de `Broadcast.Api`.*
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: **188/188 superadas** (0 fallidas, 0 omitidas).
- `npm run build --prefix web`: **exit 0** (`tsc -b && vite build`).
- Auditoría `AGENTS.md`: **0** OIDs SNMP literales (`1.3.6.1`) en `src/`, **0** sockets/`ITransport` en `src/Broadcast.Api`.

## Capacidades Implementadas
- **VH-1 (Protocolo & API)**: `RouterConfigurationSnapshot`, `RouterLockOwnership`, `SerialPortDirection`, `PortHardwareStatus`, `IRouterConfigurationControl`, `VideohubCodec` v2.8, `VideohubDriver` (`ITelemetryProvider` + `IRouterConfigurationControl`), `VideohubTcpSimulator` v2.8 multi-cliente, `/router-config*`, `/ports/label`, SignalR `RouterConfigurationChanged`.
- **VH-2 (Catálogo, Presets & Setup UI)**: `PortMediaType` (`Sdi6G`, `OpticalSdi`, `UsbVideo`), 10 nuevas fichas Videohub en `catalog/` (21 en total), 9 nuevos presets en `SimulatorPresetCatalog` (incl. `universal-videohub-72`), `VideohubSetupPanel.tsx` (Chassis, Labels Live+CSV, Locks/`Force Unlock`, Take Mode & RS-422), `RouterMatrixPanel.tsx` multi-nivel (`Video`/`Monitoring`/`Serial`) con locks `O`/`L`.
- **VH-3 (Signal Flow Videohub)**: `TopologyLiveStateDto.RouterConfigsByDevice` en `GET /api/topology/live-state`; `inferSignalTypeFromPortMedia`; agrupación visual (`Video SDI`, `Monitoring OUT`, `RS-422 Serial`, `Sync / Aux / Power`), handles sin colisiones (`in-N`/`out-N`, `out-mon-N`, `out-ser-N`, `in-aux-N`/`out-aux-N`), selector `All | Connected | Bancos` para matrices ≥ 24 puertos (puertos cableados siempre visibles), pills `BNC`/`OPT`/`NONE`, `CTRL`/`SLV`/`AUTO`, locks `O`/`L`, auto-tipado en `onConnect` y botón **`Open Internal Setup`** en `TopologyInspector`.
- **Resto del stack**: SW-P-08, TSL UMD v3.1/v5.0, AMWA NMOS IS-04/05, SNMP declarativo, `Virtual Studio`, `Signal Probe`, `Studio Lab` y 5 perfiles SNMP.

## Próximos Pasos Candidatos
1. Hacer commit de **VH-1 + VH-2 + VH-3** (incluyendo specs `videohub-roadmap.md` y `vh-phase1..3`).
2. Reiniciar la instancia externa de `Broadcast.Api` y probar en vivo el escenario Videohub (p. ej. `--preset universal-videohub-72` o `--preset videohub-40x40-12g`) desde Operations y Signal Flow.
