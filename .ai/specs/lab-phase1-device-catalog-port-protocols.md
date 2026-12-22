# Spec: Fase 1 — Catálogo Declarativo de Equipos, Protocolos por Puerto y Validación de Compatibilidad

- **Slug**: `lab-phase1-device-catalog-port-protocols`
- **Estado**: `done`
- **Fecha**: `2026-12-22`
- **Roadmap**: [broadcast-lab-roadmap.md](broadcast-lab-roadmap.md)

## 1. Objetivo y No-Objetivos
- **Objetivo**: Definir un catálogo declarativo en JSON (`/catalog/*.json`) que describa cada equipo broadcast de una cadena de TV o productora: rol operativo, canal/protocolo de control (TCP/IP, UDP, Serie RS-232/422, HTTP/WS, SNMP o Virtual), lista de entradas/salidas con su protocolo/medio de señal (`3G-SDI`, `12G-SDI`, `ST 2110 Fibra`, `AES`, `MADI`, `Dante`, `TSL UMD`, `GPI`, `Genlock`, `PTP`, `AC Power`, etc.), operaciones soportadas y guía de configuración. Validar compatibilidad entre puertos al cablear en `Signal Flow Topology`.
- **No-objetivos**: No implementa drivers de protocolos propietarios sin especificación (Ember+, Ross NK, SCTE-104); no incluye superficies de control virtual (Fase 2), propagación de señal viva (Fase 3) ni orquestación de escenarios (Fase 4). No modifica `Broadcast.Transports`, `Broadcast.Protocols` ni `Broadcast.Drivers`.

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | Enums `PortMediaType`, `DeviceRole`, `ControlTransportKind`; records `PortBlueprint`, `OperationDescriptor`, `DeviceBlueprint`, `PortCompatibilityResult`; validador puro `PortCompatibilityValidator`. | Sí (cero dependencias externas) |
| `Broadcast.Contracts` | Interfaz segregada `IDeviceCatalogProvider` (`GetAllAsync`, `GetByIdAsync`). | Sí (solo `Broadcast.Core`) |
| `Broadcast.Transports` | Ninguno. | N/A |
| `Broadcast.Protocols` | Ninguno. | N/A |
| `Broadcast.Drivers` | Ninguno. | N/A |
| `Broadcast.Infrastructure` | `JsonDeviceCatalogLoader` (lee `/catalog/*.json`, valida path traversal y esquema JSON) + campo opcional retrocompatible `BlueprintId` en `DeviceConfigurationEntity` (con `ALTER TABLE` seguro si falta). | Sí |
| `Broadcast.Api` | `GET /api/catalog` (`Viewer`), `GET /api/catalog/{blueprintId}` (`Viewer`), `POST /api/topology/validate-link` (`Viewer`), copia de `catalog/` al directorio de salida. | Sí (cero sockets / `ITransport`) |
| `catalog/` | Fichas declarativas JSON iniciales (10 equipos broadcast representativos). | N/A |
| `web/` | Tipos/API en `broadcast.ts`/`apiClient.ts`; selector de catálogo en `DeviceConfigModal.tsx` (autorrellena driver, puerto, descripción y guía); badges de protocolo por puerto en `TopologyView.tsx`/`TopologyInspector.tsx` y aviso no bloqueante de incompatibilidad al cablear. | Sí |

## 3. Contratos, DTOs o Esquema Declarativo
- **`Broadcast.Core/DeviceCatalog.cs`**:
  - `PortMediaType`: `Sdi3G`, `Sdi12G`, `FiberSt2110`, `AesAudio`, `Madi`, `Dante`, `TslUmd`, `Gpi`, `Genlock`, `Ptp`, `EthernetControl`, `Rs232`, `Rs422`, `AcPower`, `Generic`.
  - `DeviceRole`: `Ingest`, `Production`, `Mcr`, `Playout`, `Distribution`, `Infrastructure`.
  - `ControlTransportKind`: `Tcp`, `Udp`, `Serial`, `HttpRest`, `WebSocket`, `Snmp`, `Virtual`.
  - `PortBlueprint(int Index, string Label, RouterPortDirection Direction, PortMediaType MediaType, string? ProtocolName = null, string? Description = null)`.
  - `OperationDescriptor(string Name, string Description, string? Capability = null)`.
  - `DeviceBlueprint(string Id, string Name, DeviceRole Role, string DriverType, ControlTransportKind ControlTransport, int DefaultPort, string ControlProtocol, string Description, string? ConfigurationGuide, string? SnmpProfilePath, IReadOnlyList<PortBlueprint> Ports, IReadOnlyList<OperationDescriptor> Operations)`.
  - `PortCompatibilityResult(bool IsCompatible, string Severity, string? WarningMessage, string? Suggestion)`.
- **`PortCompatibilityValidator.Validate(PortBlueprint? source, PortBlueprint? target)`**:
  - Compatible exacto: mismo `MediaType` (o cualquiera es `Generic`).
  - Compatible con aviso: `Sdi3G` → `Sdi12G` (`Info`: downgrade/upgrade soportado según equipo).
  - Incompatible: p. ej. `FiberSt2110` → `Sdi3G` (`Warning`: requiere Gateway SDI↔IP), `AesAudio` → `TslUmd` (`Error`), `AcPower` → señal de vídeo/audio (`Error`).
- **Fichas iniciales en `catalog/`**:
  1. `bmd-videohub-16x16.json` (TCP 9990, `3G-SDI`, `RouterControl` + `RouterLockControl`)
  2. `probel-sirius-32x32.json` (TCP 8910, `3G-SDI`, `RouterControl`)
  3. `nmos-sdi-ip-gateway.json` (HTTP/WS 8010, entradas `3G-SDI` / salidas `ST 2110 Fibra` + `PTP`)
  4. `tsl-multiviewer-8ch.json` (UDP/TCP 40001, entradas `3G-SDI` + `TSL UMD`)
  5. `virtual-camera-sdi.json` (Virtual, salida `3G-SDI`, entrada `Genlock`/`Tally`)
  6. `virtual-playout-server.json` (Virtual, salida `3G-SDI` + `AES`, control `EthernetControl`)
  7. `tx-encoder-srt.json` (Virtual/SNMP, entrada `3G-SDI` + `AES` + `AC Power`)
  8. `spg-ptp-generator.json` (Virtual/SNMP, salidas `Genlock` + `PTP` + `3G-SDI Bars`)
  9. `ups-mcr-rfc1628.json` (SNMP 161, perfil `ups-rfc1628.json`, salidas `AC Power`)
  10. `fiber-switch-core.json` (SNMP 161, perfil `switch-ifmib.json`, puertos `FiberSt2110` + `EthernetControl`)
- **Endpoints HTTP**:
  - `GET /api/catalog` (`Viewer`) → `IReadOnlyList<DeviceBlueprint>`
  - `GET /api/catalog/{blueprintId}` (`Viewer`) → `DeviceBlueprint` (`404` si no existe, `400` si slug inválido)
  - `POST /api/topology/validate-link` (`Viewer`) → `PortCompatibilityResult`
- **Confirmación de reglas**: sin `IDevice` monolítica, sin OIDs SNMP literales en `.cs`, sin sockets ni `ITransport` en `Broadcast.Api`.

## 4. Plan TDD (Red → Green → Refactor)
- [x] **Red**: crear `tests/Broadcast.Tests/DeviceCatalogTests.cs`:
  - Carga válida de todos los JSON de `/catalog` y unicidad de `Id`.
  - Protección contra path traversal en `GetByIdAsync("../appsettings.json")`.
  - Matriz de compatibilidad en `PortCompatibilityValidator` (`Sdi3G↔Sdi3G`, `Sdi3G→Sdi12G`, `FiberSt2110→Sdi3G`, `AcPower→Sdi3G`).
  - Integración HTTP `GET /api/catalog`, `GET /api/catalog/{id}`, `POST /api/topology/validate-link` y verificación RBAC (`Viewer`).
- [x] **Green**: implementar `Core` → `Contracts` → `Infrastructure` → `catalog/*.json` → `Api` → `web/`.
- [x] **Refactor**: 0 warnings; ejecutar `dotnet build`, `dotnet test` y `npm run build --prefix web`.

## 5. Criterios de Aceptación
- [x] Los 10 archivos declarativos en `catalog/*.json` cargan y validan sin errores al arrancar la API.
- [x] `DeviceConfigModal` permite elegir un equipo desde el catálogo, mostrando descripción, transporte, puertos y operaciones, y rellena automáticamente el formulario.
- [x] `TopologyView` / `TopologyInspector` muestran el protocolo de cada puerto (`3G-SDI`, `ST 2110`, `TSL UMD`, etc.) y alertan si se enlazan puertos incompatibles.
- [x] Cero OIDs SNMP literales en `.cs` y cero sockets en `Broadcast.Api`.
- [x] `dotnet build`, `dotnet test` y `npm run build --prefix web` terminan con código 0.
