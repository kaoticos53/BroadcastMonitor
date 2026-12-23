# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-23
- **Rama / HEAD base**: `master` (`fb7e106` — **10/10 fases del roadmap** commiteadas; **fix SimulatedVideohub blueprint-aware** completo y verificado, pendiente de commit)
- **Estado general**: Roadmap completo (**A1–A3, B1–B3, C1–C2, D1–D2**), **VH-1..VH-3**, **Studio Lab**, **Signal Flow** y simulación interna fiel por modelo de catálogo (`SimulatedVideohubDriver` / `SimulatedRouterOptions`).

## Última Verificación Conocida
- `dotnet build -c Release BroadcastMonitor.sln`: **0 advertencias, 0 errores** (9 proyectos).
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: **238/238 superadas** (0 fallidas, 0 omitidas).
- `npm test --prefix web`: **7/7 suites, 17/17 tests superados** (0 fallidos, 0 omitidos).
- `npm run build --prefix web`: **exit 0**, **0 warnings de chunk > 500 kB** (`index-DLGckPvB.js` = `79.19 kB`).
- Auditoría `AGENTS.md`: **0** OIDs SNMP literales (`1.3.6.1`), **0** sockets en `Broadcast.Api`.

## Cambio Reciente
- **Fix de tamaño y capacidades en matrices simuladas (`SimulatedVideohubDriver` + `DriverFactory`)**:
  - `SimulatedRouterDriver` ahora admite `SimulatedRouterOptions` (`InputLabels`, `OutputLabels`, `LockedOutputs`), manteniendo intacto el 8×8 por defecto para `sim-router-1`.
  - Nuevo `SimulatedVideohubDriver` (`IDeviceDriver`, `IRouterControl`, `IRouterLockControl`, `IRouterConfigurationControl`, `ITelemetryProvider`) con niveles `Video`/`Monitoring`/`Serial`, etiquetas en caliente, locks `U`/`O`/`L`/`F`, `Take Mode`, `RS-422` y estados `Bnc`/`Optical`.
  - `DriverFactory.CreateSimulatedRouterDriver` resuelve `config.BlueprintId` (vía `DeviceCatalogOptions`) o `inputCount`/`outputCount` en `SettingsJson`, y `DeviceConfigModal.tsx` añade pistas de `HyperDeck`/`EmberPlus`/`SimulatedRouter`.
- **Fix de conector RS-422 como DB9 D-Sub (no BNC)**:
  - `SimulatedVideohubDriver` ya no crea un puerto `Input` espurio en nivel `Serial` (alineado con `VideohubDriver`, solo `Output` bidireccional).
  - `TopologyView.tsx` aísla `group === 'video'` para `videoInputStatuses` y `findBpPort`, soporta `in-ser-${index}` y muestra pill `DB9` (`port-hw-db9`) en lugar de `BNC` para puertos serie.
  - `VideohubSetupPanel.tsx`, `TopologyInspector.tsx` y los 8 JSON de catálogo Blackmagic especifican `DB9 D-Sub` (`RS-422 / Sony 9-Pin (DB9 D-Sub)`).
- **Matriz XY compacta (`RouterMatrixPanel`)**:
  - Toggle `Mnemonic` (por defecto, solo mnemónico con columnas verticales `26px`) / `#` (solo número `24×24px`), celdas `24px`, locks compactos `U`/`O`/`L`/`F`, `XyMatrixGrid` memoizado con crosshair CSS y readout en vivo al hacer hover.

## Próximos Pasos Candidatos
1. Reiniciar la instancia en ejecución (`.\run.ps1 -Stop` y `.\run.ps1`) para cargar la matriz 40×40 con RS-422 identificado como `DB9`.
2. Hacer commit de ambos fixes si el usuario lo solicita.
