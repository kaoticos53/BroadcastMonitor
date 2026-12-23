# Sesión 2026-12-23 — TWIN-5: Paridad de catálogo, Plant Mode Switcher y limpieza legacy

## Objetivo
- Hacer commit limpio de **TWIN-4** (sin `git push`).
- Implementar y verificar **TWIN-5** ([twin-phase5-catalog-parity-hybrid-workflows-and-legacy-cleanup.md](../specs/twin-phase5-catalog-parity-hybrid-workflows-and-legacy-cleanup.md)) cerrando el roadmap *Digital Twin* **5/5**.

## Cambios Clave
- Commit TWIN-4: `2d5a1f8` (`feat(web): implement TWIN-4 Simulator Bench UI, Wire Log, and virtual front panels`).
- `src/Broadcast.Core/DeviceCatalog.cs`: record `BlueprintSimulatorDefaults` y propiedad opcional `SimulatorDefaults` en `DeviceBlueprint`.
- `src/Broadcast.Infrastructure/Runtime/SimulatedEndpointAllocator.cs`: soporte a `blueprint.SimulatorDefaults.DefaultSimulatorSettingsJson`.
- `catalog/*.json`: `simulatorDefaults` (UTF-8 sin BOM) en las 17 fichas con protocolo (11 Videohub, HyperDeck, SW-P-08, TSL UMD, NMOS, Switch IF-MIB, UPS RFC 1628).
- `src/Broadcast.Api/Models/ApiDtos.cs` y `src/Broadcast.Api/Endpoints/ConfigEndpoints.cs`: `POST /api/config/devices/switch-mode` (`Admin`, `dryRun`, `PLANT_MODE_SWITCH`) y `GET /api/config/drivers/metadata` (`Viewer`).
- `web/src/components/PlantModeModal.tsx`, `DeviceConfigModal.tsx`, `web/src/types/broadcast.ts`, `web/src/services/apiClient.ts`, `web/src/styles.css`.
- Tests: `tests/Broadcast.Tests/TwinParityAndSwapTests.cs` (3 tests incl. E2E `SwapSimulatedToReal_PreservesTopologyLabelsSalvosSnapshotsAndRules`), `web/src/components/DeviceConfigModal.test.tsx` (+2), `web/src/components/PlantModeModal.test.tsx` (1).

## Decisiones
- **ADR-47**: los *fakes* legados (`SimulatedRouter`, `SimulatedVideohub`, `SimulatedTelemetry`) se ocultan del alta nueva en `DeviceConfigModal.tsx` pero siguen siendo editables (con aviso `Legacy`) y compatibles con tests/configs antiguos.
- `SwitchPlantModeAsync` calcula IPs loopback de vista previa sobre una copia `workingConfigs` en `dryRun` sin mutar SQLite ni auditar; en ejecución real continúa ante fallos por equipo reportando `SkippedReason`.

## Verificación
- `dotnet build -c Release BroadcastMonitor.sln`: **0 advertencias, 0 errores**.
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: **272/272 superadas**, 0 fallidas, 0 omitidas.
- `npm test --prefix web`: **11/11 suites, 35/35 tests superados**.
- `npm run build --prefix web`: **exit 0**, `index` = `101.83 kB`, `SimulatorBenchView` = `23.04 kB`, **0 warnings > 500 kB**.
- Auditoría `AGENTS.md`: `OIDs=0 ApiSockets=0 LowerLayerDiff=0 CatalogBomFiles=0`.

## Siguiente Paso
- Hacer commit de **TWIN-5** cuando el usuario lo solicite.
