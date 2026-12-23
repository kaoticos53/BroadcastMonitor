# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-23
- **Rama / HEAD base**: `master` (`5ea7667` — **TWIN-5** commiteado; fixes post-TWIN-5 listos para commit)
- **Estado general**: Roadmap evolución **10/10**, **VH-1..VH-3**, **Studio Lab**, **SIG-1..SIG-3**, trazado **`Sin señal`**, arranque limpio sin demos legacy y **Digital Twin TWIN-1..TWIN-5 (5/5 `done`)** completados.

## Última Verificación Conocida
- `dotnet build -c Release BroadcastMonitor.sln`: **0 advertencias, 0 errores**.
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: **273/273 superadas**, 0 fallidas, 0 omitidas.
- `npm test --prefix web`: **11/11 suites, 37/37 tests superados**.
- `npm run build --prefix web`: **exit 0**, **0 warnings de chunk > 500 kB** (`SimulatorBenchView` = `23.04 kB`, `index` = `102.16 kB`).
- Auditoría `AGENTS.md`: `OIDs=0 ApiSockets=0 LowerLayerDiff=0 CatalogBomFiles=0`.

## Cambios Recientes (Fixes post-TWIN-5)
- **`DeviceConfigModal.tsx`**: movido `plantModeSummary = useMemo(...)` por encima de `if (!open) return null;` (corrige crash Rules of Hooks al pulsar **Manage**). Test de regresión en `DeviceConfigModal.test.tsx`.
- **`EventBusBridgeService.cs` / `DeviceManagerService.cs` / `Program.cs`**: reconciliación automática de alarmas `CONNECTION_LOST` activas obsoletas en SQLite al pasar un driver a `Connected` (evita que puertos conectados muestren `Sin señal` tras reinicios). `EventBusBridgeService` registrado antes de `DeviceManagerService`. Test E2E en `TwinParityAndSwapTests.cs`.
- **`signalPath.ts` / `TopologyView.tsx` / `App.tsx`**: `resolveLivePortSignal` prioriza `SignalEssence` vivo sobre flags obsoletos, `TopologyView` inyecta impacto vivo en los puertos y `App.tsx` refresca `resolvedPortLabelsByDevice` ante `AlarmRaised`/`AlarmCleared`/`ConnectionStateChanged`.

## Próximos Pasos
1. Reiniciar la aplicación (`.\run.ps1`) para aplicar los fixes sobre `broadcast_monitor.db` y limpiar `mtx 1:connection_lost`.
2. Definir el siguiente roadmap o bloque de mejoras.
