# Spec: TWIN-5 — Paridad de catálogo, flujo híbrido/global y limpieza de *fakes* legados

- **Slug**: `twin-phase5-catalog-parity-hybrid-workflows-and-legacy-cleanup`
- **Estado**: `draft`
- **Fecha**: `2026-12-23`
- **Roadmap**: [digital-twin-simulators-roadmap.md](digital-twin-simulators-roadmap.md) (Fase 5 de 5)
- **Dependencias**: `TWIN-2`, `TWIN-3`, `TWIN-4`

## 1. Objetivo y No-Objetivos
- **Objetivo**: Cerrar la transición al laboratorio *Digital Twin* con experiencia fluida de cambio **Simulado ↔ Real** y sin confusión de drivers duplicados:
  1. Añadir metadatos opcionales `simulatorDefaults` en los JSON de `/catalog/*.json` (Videohub, HyperDeck, SW-P-08, TSL UMD, NMOS, Ember+, SNMP Switch/UPS/SFP Probe) para que al elegir cualquier equipo del catálogo en modo `Simulated` se configure automáticamente su simulador fiel.
  2. Incorporar el **Selector Global de Modo de Planta** (`All Simulated` | `All Real` | estado `Hybrid`) con vista previa de equipos afectados y endpoint `POST /api/config/devices/switch-mode` (`Admin`, `AuditLogs`: `PLANT_MODE_SWITCH`).
  3. Retirar del selector de *nuevos equipos* en `DeviceConfigModal.tsx` los drivers *fake* legados (`SimulatedRouter`, `SimulatedVideohub`, `SimulatedTelemetry`) —marcándolos como `Deprecated (Legacy)` en la API/UI— mientras se mantienen agrupados como **Diagram Utilities** los elementos sin protocolo físico estándar (`Virtual Switcher` y `Signal Source`), sin romper tests ni configuraciones previas.
  4. Validar mediante una prueba E2E completa que un flujo entero (**Topología + cables + etiquetas de puerto + Salvo + Snapshot + Regla de automatización**) creado en modo `Simulated` sigue funcionando **sin cambios** al conmutar a un endpoint `Real` (otro listener de protocolo real).
- **No-objetivos**:
  - No borrar todavía las clases C# `SimulatedRouterDriver` / `SimulatedTelemetryDriver` usadas por tests unitarios antiguos (`ApiIntegrationTests`, `SecurityAndAuditTests`, etc., con `Simulation:Enabled=true`).
  - No inventar protocolos ni OIDs SNMP en `catalog/*.json`.

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | Record opcional `BlueprintSimulatorDefaults` en `DeviceBlueprint` (`DefaultSimulatedPort`, `SupportsSimulation`, `DefaultSimulatorSettingsJson`). | Sí (cero dependencias externas). |
| `Broadcast.Contracts` | Ninguno. | N/A |
| `Broadcast.Transports` | Ninguno. | N/A |
| `Broadcast.Protocols` | Ninguno. | N/A |
| `Broadcast.Drivers` | Ninguno. | N/A |
| `Broadcast.Infrastructure` | `JsonDeviceCatalogLoader` deserializa `simulatorDefaults` opcional. | Sí |
| `Broadcast.Api` | `POST /api/config/devices/switch-mode` en `ConfigEndpoints.cs` (`Admin`, `AuditLogs`: `PLANT_MODE_SWITCH`); metadato `isLegacyFake` / `category` en `GET /api/config/drivers` (o `DriverMetadataDto` sin romper el endpoint actual). | Sí |
| `catalog/*.json` | Añadir `simulatorDefaults` a las fichas Videohub, HyperDeck, SW-P-08, TSL UMD, NMOS, Ember+ y SNMP (`switch-ifmib`, `ups-rfc1628`, `lab-sdi-sfp-probe`). | Sí |
| `web/` | En `DeviceConfigModal.tsx`: ocultar *fakes* legados al crear equipo nuevo (solo visibles al editar un equipo ya existente con ese driver), agrupar `Diagram Utilities` (`SimulatedSwitcher`, `SimulatedSignalSource`) y añadir botón **Plant Mode (`All Sim` / `All Real`)** con modal de confirmación previa. | Sí |
| `tests/Broadcast.Tests` | Test E2E `SwapSimulatedToReal_PreservesTopologyLabelsSalvosSnapshotsAndRules` + test de `switch-mode` con RBAC y `AuditLogs` + validación de todos los `catalog/*.json`. | Sí |

## 3. Contratos, DTOs o Esquema Declarativo

### 3.1 `BlueprintSimulatorDefaults` en `/catalog/*.json`
```json
"simulatorDefaults": {
  "supportsSimulation": true,
  "defaultSimulatedPort": 9990,
  "defaultSimulatorSettingsJson": "{\"videoInputs\":40,\"videoOutputs\":40,\"modelName\":\"Smart Videohub 40x40 12G\"}"
}
```
- Opcional y retrocompatible en `DeviceBlueprint`.

### 3.2 `POST /api/config/devices/switch-mode`
- Request: `{ "targetMode": "Real" | "Simulated", "deviceIds": ["..."] /* opcional; vacío = todos los equipos compatibles */, "dryRun": true | false }`
- Response: lista de cambios `{ deviceId, previousMode, nextMode, targetEndpoint, skippedReason? }`.
- Solo afecta a equipos cuyo `DriverType` tiene paridad en el daemon (omite `Diagram Utilities` y legados informando `skippedReason`).
- Registra `PLANT_MODE_SWITCH` en `AuditLogs` cuando `dryRun == false`.

## 4. Plan TDD (Red → Green → Refactor)
- [ ] **Red** (Backend):
  - `CatalogBlueprints_AllProtocolDevices_DefineValidSimulatorDefaults`: valida que todos los JSON en `catalog/` sean UTF-8 sin BOM válidos y que los equipos con protocolo declaren `simulatorDefaults`.
  - `SwitchPlantMode_DryRunPreviewsChanges_LiveRunSwitchesOnlyCompatibleDevices_AndAudits`: `Admin` ejecuta `dryRun` (sin cambios), luego `live` (cambia compatibles, omite utilidades de diagrama), `Viewer`/`Operator` reciben `403`.
  - `SwapSimulatedToReal_PreservesTopologyLabelsSalvosSnapshotsAndRules`: levanta dos `VideohubTcpSimulator` independientes (simulando "equipo simulado" y "hardware real"), crea topología, etiquetas de puerto, salvo, snapshot y regla en modo `Simulated`, cambia a `Real`, y comprueba que todas las referencias y ejecuciones funcionan intactas.
- [ ] **Red** (Frontend):
  - `DeviceConfigModal.test.tsx`: al crear equipo nuevo no aparecen los *fakes* legados; al editar uno existente se muestra con aviso *Legacy*.
  - `PlantModeModal.test.tsx`: muestra el preview devuelto por `dryRun` y solo aplica al confirmar.
- [ ] **Green**: Actualizar `DeviceCatalog.cs`, `catalog/*.json`, `ConfigEndpoints.cs`, `DeviceConfigModal.tsx` y crear el modal de modo global de planta.
- [ ] **Refactor**: Confirmar 0 warnings, `OIDs=0 ApiSockets=0`, ejecutar `dotnet build -c Release`, `dotnet test -c Release`, `npm test --prefix web` y `npm run build --prefix web`.

## 5. Criterios de Aceptación
- [ ] Todas las fichas de equipos con protocolo en `/catalog/*.json` declaran `simulatorDefaults` válidos y coherentes.
- [ ] `POST /api/config/devices/switch-mode` permite previsualizar y cambiar toda la planta (o un subconjunto) entre `Simulated` y `Real` con auditoría y RBAC.
- [ ] Los drivers *fake* legados dejan de aparecer al crear nuevos equipos, manteniendo intactas las utilidades de diagrama (`Virtual Switcher`, `Signal Source`) y la compatibilidad con tests/configs antiguos.
- [ ] La prueba E2E demuestra intercambio 1:1 `Simulated` → `Real` con **0 pérdidas** en topología, etiquetas, salvos, snapshots y automatización.
