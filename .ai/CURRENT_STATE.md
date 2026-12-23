# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-23
- **Rama / HEAD base**: `master` (`2d5a1f8` — **TWIN-4** commiteado; **TWIN-5** completo y verificado, pendiente de commit)
- **Estado general**: Roadmap evolución **10/10**, **VH-1..VH-3**, **Studio Lab**, **SIG-1..SIG-3**, trazado **`Sin señal`**, arranque limpio sin demos legacy y **Digital Twin TWIN-1..TWIN-5 (5/5 `done`)** completados.

## Última Verificación Conocida (TWIN-5)
- `dotnet build -c Release BroadcastMonitor.sln`: **0 advertencias, 0 errores**.
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: **272/272 superadas**, 0 fallidas, 0 omitidas.
- `npm test --prefix web`: **11/11 suites, 35/35 tests superados** (incluye `PlantModeModal.test.tsx` y `DeviceConfigModal.test.tsx`).
- `npm run build --prefix web`: **exit 0**, **0 warnings de chunk > 500 kB** (`SimulatorBenchView` = `23.04 kB`, `index` = `101.83 kB`).
- Auditoría `AGENTS.md`: `OIDs=0 ApiSockets=0 LowerLayerDiff=0 CatalogBomFiles=0`.

## Cambio Reciente (TWIN-5)
- **`Broadcast.Core` / `Broadcast.Infrastructure`**: `BlueprintSimulatorDefaults` opcional en `DeviceBlueprint`; `SimulatedEndpointAllocator.BuildSimulatorOptionsJson` usa `defaultSimulatorSettingsJson` como fallback declarativo.
- **`catalog/*.json`**: añadido `simulatorDefaults` (UTF-8 sin BOM) en las 17 fichas con protocolo (`11 Videohub`, `HyperDeck`, `SW-P-08`, `TSL UMD`, `NMOS`, `fiber-switch-core`, `ups-mcr-rfc1628`).
- **`Broadcast.Api`**: `POST /api/config/devices/switch-mode` (`Admin`, `dryRun` + `AuditLogs`: `PLANT_MODE_SWITCH`) y `GET /api/config/drivers/metadata` (`Viewer`) en `ConfigEndpoints.cs` y `ApiDtos.cs`.
- **`web/`**: nuevo `PlantModeModal.tsx` (vista previa `dryRun` + confirmación), `DeviceConfigModal.tsx` (agrupación `Protocol Drivers`/`Diagram Utilities`, ocultamiento de *fakes* legados al crear, aviso `Legacy` al editar, carga de `simulatorDefaults`), `apiClient.switchPlantMode`, tipos en `broadcast.ts`, estilos en `styles.css`.
- **Tests**: `tests/Broadcast.Tests/TwinParityAndSwapTests.cs` (3 tests incl. E2E `Simulated` → `Real`), `DeviceConfigModal.test.tsx` (+2), `PlantModeModal.test.tsx` (1).

## Próximos Pasos
1. Hacer commit de **TWIN-5** cuando el usuario lo indique (no `git push`).
2. Definir siguiente roadmap o probar flujo completo en vivo con `.\run.ps1`.
