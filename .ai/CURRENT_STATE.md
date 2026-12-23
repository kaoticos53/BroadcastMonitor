# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-23
- **Rama / HEAD base**: `master` (`3403450` — **Signal Intelligence 3/3** commiteado; **trazado estricto de señales + `Sin señal` + fuente simulada renombrable** completo y verificado, pendiente de commit)
- **Estado general**: Roadmap evolución **10/10**, **VH-1..VH-3**, **Studio Lab**, **SIG-1..SIG-3** y trazado conectado-solo con **`Sin señal`** completados.

## Última Verificación Conocida
- `dotnet build -c Release BroadcastMonitor.sln`: **0 advertencias, 0 errores** (9 proyectos).
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: **251/251 superadas** (0 fallidas, 0 omitidas).
- `npm test --prefix web`: **9/9 suites, 25/25 tests superados** (0 fallidos, 0 omitidos).
- `npm run build --prefix web`: **exit 0**, **0 warnings de chunk > 500 kB** (`index--WG3nFFe.js` = `92.32 kB`).
- Auditoría `AGENTS.md`: **0** OIDs SNMP literales (`1.3.6.1`), **0** sockets en `Broadcast.Api`; `catalog/*.json` UTF-8 sin BOM válidos.

## Cambio Reciente
- **Trazado estricto de señal conectada (`Sin señal`) + Fuente de señal simulada gestionable vía `Manage Devices`**:
  - `ISignalSourceProvider.SetSignalNameAsync` + `SimulatedSignalSourceDriver` (comando `set_signal_name`, evento `SignalEssenceChangedEvent`) y sincronización desde `PUT /api/devices/{id}/port-labels`.
  - Eliminado `sim-source-1` hardcodeado de `DevelopmentSimulationHostedService` con limpieza automática en arranque si quedó en SQLite y no existe en `DeviceConfigurations`; `DELETE /api/devices/{id}` limpia también `PortLabels`.
  - `catalog/virtual-signal-source.json` añade `defaultSettingsJson`; `DeviceConfigModal.tsx` ofrece campos **Output Signal Name** y **Video Format** + badge `Signal: ...`, y `TopologyInspector`/`TopologyView` permiten **Delete Device** directamente (eliminando cables y actualizando estado en vivo).
  - `SignalLabelResolver` y `resolveLivePortSignal` (`web/src/utils/signalPath.ts`) solo propagan nombres con conexión real; cualquier puerto de vídeo/monitorización sin señal o en fallo muestra **`Sin señal`**.

## Próximos Pasos Candidatos
1. Hacer commit de estos cambios.
2. Reiniciar `.\run.ps1 -Stop` y `.\run.ps1`, abrir **Manage Devices**, añadir **Simulated Signal Source (1x SDI Out)** y cablearla en **Signal Flow**.
