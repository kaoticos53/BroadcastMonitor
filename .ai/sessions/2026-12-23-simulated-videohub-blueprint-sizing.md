# Sesión 2026-12-23 — Fix de Matrices Simuladas Blueprint-Aware (`SimulatedVideohubDriver`)

## Objetivo
Corregir el bug por el que una matriz **Blackmagic Videohub 40x40 12G** (u otro modelo del catálogo) configurada con `driverType: "SimulatedRouter"` seguía apareciendo como la matriz demo **8×8** y sin **Videohub Internal Setup**.

## Causa Raíz
`DriverFactory.CreateSimulatedRouterDriver` ignoraba `config.BlueprintId` y `config.SettingsJson`, creando siempre `SimulatedRouterDriver` con arrays estáticos 8×8 y sin `IRouterConfigurationControl`.

## Cambios Clave
- `src/Broadcast.Drivers/Simulation/SimulatedRouterDriver.cs`: añadido `SimulatedRouterOptions` (`InputLabels`, `OutputLabels`, `LockedOutputs`) con compatibilidad total para el 8×8 por defecto (`sim-router-1`).
- `src/Broadcast.Drivers/Simulation/SimulatedVideohubDriver.cs`: nuevo driver in-process que implementa `IDeviceDriver`, `IRouterControl`, `IRouterLockControl`, `IRouterConfigurationControl` y `ITelemetryProvider` (`Video`/`Monitoring`/`Serial`, `Bnc`/`Optical`, labels, locks `U`/`O`/`L`/`F`, `Take Mode`, `RS-422`).
- `src/Broadcast.Infrastructure/Runtime/DriverFactory.cs`: inyectado `DeviceCatalogOptions?` opcional y resolución síncrona segura de `BlueprintId` (o `inputCount`/`outputCount` de `SettingsJson`).
- `web/src/components/DeviceConfigModal.tsx`: añadidas pistas de `HyperDeck`/`EmberPlus`/`SimulatedRouter` y aviso informativo cuando se simula un Videohub en proceso.
- `tests/Broadcast.Tests/SimulatedVideohubBlueprintTests.cs`: 4 tests (40×40 Videohub, Universal 72 con BNC/Optical/2 Mon/4 RS-422, 16×12 por `SettingsJson`, compatibilidad 8×8) + aserción de 0 puertos `Input` en nivel `Serial`.
- **Fix RS-422 DB9 D-Sub (no BNC)**:
  - `src/Broadcast.Drivers/Simulation/SimulatedVideohubDriver.cs`: eliminado puerto `Input` espurio en nivel `Serial` (alineado con `VideohubDriver`).
  - `catalog/bmd-*.json` (8 archivos): `"protocolName"` actualizado a `"RS-422 / Sony 9-Pin (DB9 D-Sub)"`.
  - `web/src/components/TopologyView.tsx` + `web/src/styles.css`: `findBpPort` filtrado a vídeo, `videoInputStatuses` acotado a `group === 'video'`, handle `in-ser-${index}`, pill `DB9` (`.port-hw-db9`) vía `formatPortConnectorPill`, grupo `RS-422 Serial (DB9)`.
  - `web/src/components/VideohubSetupPanel.tsx` + `web/src/components/TopologyInspector.tsx`: sección/badge `DB9` en `Chassis & Status` y `Take Mode & RS-422`, y etiquetas `Video SDI HW` / `RS-422 (DB9)`.
  - `web/src/components/TopologyView.ports.test.ts` (3 tests nuevos) y aserciones `DB9` en `web/src/components/VideohubSetupPanel.test.tsx`.
- **Matriz XY compacta en `RouterMatrixPanel`**:
  - `web/src/components/RouterMatrixPanel.tsx` + `web/src/styles.css`: modo `Mnemonic` (vertical `26px`) / `#` (`24×24px`), celdas `24px`, pills `U`/`O`/`L`/`F`, `XyMatrixGrid` con `memo`, hover delegado en `<tbody>` con readout en vivo y crosshair CSS por fila.
  - `web/src/components/RouterMatrixPanel.test.tsx`: añadido 3er test cubriendo `Mnemonic`, `#` y hover readout.

## Verificación
- `dotnet build -c Release BroadcastMonitor.sln`: **0 advertencias, 0 errores**.
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: **238/238 superadas** (0 fallidas, 0 omitidas).
- `npm test --prefix web`: **7/7 suites, 17/17 tests superados**.
- `npm run build --prefix web`: **exit 0**, **0 warnings de chunk > 500 kB** (`index-DLGckPvB.js` = `79.19 kB`).
- Auditoría `AGENTS.md`: `OIDs=0 ApiSockets=0`; catálogo JSON UTF-8 sin BOM válido.

## Siguiente Paso
- Reiniciar la app (`.\run.ps1 -Stop` y `.\run.ps1`) y hacer commit del fix si el usuario lo confirma.
