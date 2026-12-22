# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-22
- **Rama / HEAD base**: `master` (sobre `3b15ab6` — **Signal Flow Topology** + **Broadcast Lab Fases 1–4** commiteados)
- **Estado general**: Las **6 fases** base, **Signal Flow Topology** (handles por puerto IN/OUT real) y las **4 fases de Broadcast Studio Lab** (catálogo declarativo, superficies virtuales **`Virtual Studio`**, señal viva ***Signal Essence* + *Signal Probe***, y orquestador **`Studio Lab`** con inyección de fallos y `--control-port` en simuladores) están **completas y verificadas**.

## Última Verificación Conocida
- `dotnet build -c Release BroadcastMonitor.sln`: **0 advertencias, 0 errores** (9 proyectos). *Nota: `bin/Debug` estaba bloqueado por `Broadcast.Api (648)` previo.*
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: **169/169 superadas** (0 fallidas, 0 omitidas).
- `npm run build --prefix web`: **exit 0** (`tsc -b && vite build`, solo 2 avisos benignos `/*#__PURE__*/` de Rollup en `@microsoft/signalr`).
- Auditoría `AGENTS.md`: **0** OIDs SNMP literales (`1.3.6.1`) en `src/` y `tests/`, **0** sockets/`ITransport` en `src/Broadcast.Api`.

## Capacidades Implementadas
- **Dominio/Contratos/Transportes/Codecs/Drivers**: Videohub, SW-P-08, TSL UMD v3.1/v5.0, AMWA NMOS IS-04 v1.3 + IS-05 v1.1, SNMP declarativo, `SignalPathTracer`, `DeviceCatalog` / `PortCompatibilityValidator`, `SimulatedSwitcherDriver` (`ISwitcherControl`), `SignalEssenceResolver`, `SimulatedSignalSourceDriver` (`ISignalSourceProvider`) y **`StudioLab` / `IStudioLabService`**.
- **API + SignalR (`Broadcast.Api`)**: auth opcional (`Auth:Enabled=false`), RBAC `Viewer`/`Operator`/`Admin`, `AuditLogs`, `/tallies`, `/outputs/{idx}/lock|unlock`, `/salvos`, `/history`, `/topology*`, `/catalog*`, `/devices/{id}/switcher*`, `/devices/{id}/signal-state`, **`/api/lab/*`** (deshabilitado por defecto en `Production`), `SwitcherTallyBridgeService`, SignalR (`TopologyUpdated`, `SwitcherStateChanged`, `SignalEssenceChanged`).
- **Frontend (`web/`)**: Matriz XY+Lock, `SalvoPanel`, `TallyDisplayPanel`, `DeviceDetailPanel`, `TopologyView` + `TopologyInspector`, `VirtualStudioView`, **`StudioLabDrawer`** (botón `Studio Lab` en `StatusBar`), `DeviceConfigModal`, `LoginModal`, `AuditLogPanel`.
- **Catálogo (`catalog/`)**: 11 fichas JSON. **Perfiles SNMP (`profiles/`)**: 5 perfiles RFC.
- **Simuladores (`tools/Broadcast.Simulators`)**: Videohub, SW-P-08, TSL UMD, `NmosHttpSimulator` (`8010`), **`SimulatorControlHttpServer` (`--control-port 8099`)**, escenarios `simulators/lab/{productora-tv-basica,cadena-broadcast-sdi-ip}.json` y Docker Compose (`--profile simulators`).

## Próximos Pasos Candidatos
1. Reiniciar `Broadcast.Api (648)` para probar todas las nuevas capacidades en vivo desde el navegador.
2. Ejecutar `dotnet run --project tools/Broadcast.Simulators -- --scenario simulators/studio-a.json --control-port 8099` para probar el escenario híbrido `cadena-broadcast-sdi-ip`.
3. Hacer commit cuando el usuario lo confirme.
