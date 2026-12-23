# Sesión 2026-12-23 — Trazado Conectado-Solo (`Sin señal`) y Fuente de Señal Simulada

## Objetivo
Mostrar el nombre de la señal real que llega/sale en cada entrada y salida de vídeo/monitorización, mostrando **`Sin señal`** cuando no hay ningún equipo conectado o la señal está en pérdida, y añadir un equipo simulado de 1 salida con nombre configurable para pruebas.

## Cambios Clave
- **Fuente simulada renombrable**:
  - `src/Broadcast.Contracts/ISignalSourceProvider.cs` + `src/Broadcast.Drivers/Simulation/SimulatedSignalSourceDriver.cs`: añadido `SetSignalNameAsync` y acción `set_signal_name` (emite `SignalEssenceChangedEvent`).
  - `src/Broadcast.Api/Endpoints/MonitoringEndpoints.cs`: `PUT /api/devices/{id}/port-labels` sincroniza `SetSignalNameAsync` en salidas de `ISignalSourceProvider`.
  - `src/Broadcast.Api/Services/DevelopmentSimulationHostedService.cs`: eliminado `sim-source-1` hardcodeado para que toda fuente `SimulatedSignalSource` se añada, edite y borre desde **Manage Devices**.
  - `src/Broadcast.Api/Endpoints/ConfigEndpoints.cs`: `POST`/`PUT /api/config/devices` sincronizan `signalName` con `PortLabels` + `PortLabelChangedEvent`; `DELETE` limpia etiquetas obsoletas.
  - `src/Broadcast.Api/Models/ApiDtos.cs` + `MonitoringEndpoints.cs`: `TopologyLiveStateDto.SignalEssencesByDevice` para hidratación completa.
  - `catalog/virtual-signal-source.json` + `web/src/components/DeviceConfigModal.tsx`: `defaultSettingsJson`, campos **Output Signal Name** / **Video Format**, badge `Signal: ...` en lista y refresco en vivo en `App.tsx`/`TopologyView.tsx`.
- **Trazado estricto conectado-solo + `Sin señal`**:
  - `src/Broadcast.Core/PortLabeling.cs`: las entradas sin cable conectado devuelven `null` (no su propia etiqueta); las fuentes (`sourceEssences`/`VirtualSource`) se incluyen siempre y exponen su nombre; `FollowUpstream` devuelve `"Sin señal"` ante ausencia o fallo.
  - `web/src/utils/signalPath.ts`: añadido `resolveLivePortSignal` para resolver en vivo desde `edgeMetas` (incluso antes de guardar la topología).
  - `web/src/components/TopologyView.tsx` + `web/src/styles.css` + `web/src/components/RouterMatrixPanel.tsx` + `web/src/App.tsx`: pills `← nombre` / `● nombre` / `→ nombre` / **`Sin señal`** en todos los puertos de vídeo/monitorización y modo `Traced` / hover readout en la matriz XY.
- **Tests**: ampliados `SignalLabelResolverTests.cs`, `PortLabelApiTests.cs` (ciclo completo `Manage Devices`), `signalPath.test.ts`, `RouterMatrixPanel.test.tsx` y creado `DeviceConfigModal.test.tsx`.

## Verificación
- `dotnet build -c Release BroadcastMonitor.sln`: **0 advertencias, 0 errores**.
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: **251/251 superadas** (0 fallidas, 0 omitidas).
- `npm test --prefix web`: **9/9 suites, 25/25 tests superados**.
- `npm run build --prefix web`: **exit 0**, `index-BwU3RMKs.js` = `92.12 kB`, 0 warnings > 500 kB.
- `catalog/*.json`: UTF-8 sin BOM válido; auditoría `AGENTS.md`: `OIDs=0 ApiSockets=0`.

## Siguiente Paso
- Hacer commit y reiniciar `.\run.ps1 -Stop` / `.\run.ps1` para gestionar fuentes `Simulated Signal Source` desde **Manage Devices**.
