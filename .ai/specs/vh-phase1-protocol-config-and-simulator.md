# Spec: Fase VH-1 — Protocolo Videohub v2.8 Completo, `IRouterConfigurationControl`, Simulador y API

- **Slug**: `vh-phase1-protocol-config-and-simulator`
- **Estado**: `done`
- **Fecha**: `2026-12-22`
- **Roadmap**: [videohub-roadmap.md](videohub-roadmap.md)

## 1. Objetivo y No-Objetivos
- **Objetivo**: Completar la implementación del **Blackmagic Videohub Ethernet Protocol v2.8** (TCP `9990`, alineado con `bitfocus/companion-module-bmd-videohub`) para que tanto un **hardware real** como `VideohubTcpSimulator` expongan y permitan modificar su configuración interna en caliente: `PROTOCOL PREAMBLE`, `END PRELUDE`, `CONFIGURATION` (`Take Mode`), renombrado real de etiquetas (`INPUT`/`OUTPUT`/`MONITORING`/`SERIAL PORT LABELS`), `SERIAL PORT DIRECTIONS` (`control`/`slave`/`auto`), estado físico `VIDEO INPUT/OUTPUT STATUS` (`BNC`/`Optical`/`None`) y propiedad de bloqueos (`U`/`O`/`L`/`F`).
- **No-objetivos**: No implementa UDP (el protocolo oficial Videohub es exclusivamente TCP `9990`); no añade todavía las fichas de catálogo de toda la serie ni la UI **`VideohubSetupPanel`** (Fase VH-2), ni la agrupación/paginación por bancos en `Signal Flow` (Fase VH-3).

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | Enums `RouterLockOwnership` (`Unlocked`, `Owned`, `LockedByOther`), `SerialPortDirection` (`Control`, `Slave`, `Auto`), `PortHardwareStatus` (`Unknown`, `Bnc`, `Optical`, `None`); record `RouterConfigurationSnapshot`; parámetro opcional retrocompatible `LockOwnership` en `Crosspoint` / `RouterPort`. | Sí (cero dependencias externas) |
| `Broadcast.Contracts` | Interfaz segregada `IRouterConfigurationControl` (`GetConfigurationAsync`, `SetPortLabelAsync`, `SetTakeModeAsync`, `SetSerialPortDirectionAsync`) + `RouterConfigurationChangedEvent` (`IDomainEvent`). | Sí (solo `Broadcast.Core`) |
| `Broadcast.Transports` | Ninguno (reutiliza `TcpTransport`). | N/A |
| `Broadcast.Protocols` | Ampliación de `VideohubModels.cs` y `VideohubCodec.cs` con `VideohubProtocolPreambleMessage`, `VideohubEndPreludeMessage`, `VideohubConfigurationMessage` y `VideohubSerialDirectionsMessage`. | Sí (puro, sin sockets/E/S) |
| `Broadcast.Drivers` | `VideohubDriver` implementa `IRouterConfigurationControl` + `ITelemetryProvider` ligero (parámetros de chasis `model_name`, `protocol_version`, `take_mode`, `locked_outputs`), rastrea `U`/`O`/`L`, `BNC`/`Optical`/`None`, `SERIAL PORT DIRECTIONS` y envía comandos de configuración vía ventana FIFO ACK. | Sí |
| `Broadcast.Infrastructure` | `InMemoryDeviceRegistry.ResolveCapabilities` expone `"RouterConfigurationControl"`; `InMemoryMonitoringStateStore` almacena el último `RouterConfigurationSnapshot`. | Sí |
| `Broadcast.Api` | Endpoints `GET /api/devices/{id}/router-config` (`Viewer`), `PUT /api/devices/{id}/ports/label` (`Operator`), `PUT /api/devices/{id}/router-config/take-mode` (`Admin`), `PUT /api/devices/{id}/router-config/serial-direction` (`Admin`); SignalR `RouterConfigurationChanged`; `AuditLogs`. | Sí (cero sockets / `ITransport`) |
| `tools/Broadcast.Simulators` | `VideohubTcpSimulator` emite `PROTOCOL PREAMBLE: Version: 2.8`, `CONFIGURATION:`, `SERIAL PORT DIRECTIONS:`, `VIDEO INPUT/OUTPUT STATUS:`, `END PRELUDE:`; procesa `LABELS`, `CONFIGURATION`, `SERIAL PORT DIRECTIONS`, `SERIAL PORT ROUTING/LOCKS` y `ForceUnlock ('F')` con broadcast multi-cliente. | Sí (solo `Broadcast.Protocols`) |
| `web/` | Ninguno en esta fase (UI completa en Fase VH-2). | N/A |

## 3. Contratos, DTOs o Esquema Declarativo
- **`IRouterConfigurationControl` (`Broadcast.Contracts`)**:
  ```csharp
  public interface IRouterConfigurationControl
  {
      Task<RouterConfigurationSnapshot> GetConfigurationAsync(CancellationToken cancellationToken = default);
      Task SetPortLabelAsync(RouterPortDirection direction, int index, string label, string level = "Video", CancellationToken cancellationToken = default);
      Task<RouterConfigurationSnapshot> SetTakeModeAsync(bool enabled, int? outputIndex = null, CancellationToken cancellationToken = default);
      Task<RouterConfigurationSnapshot> SetSerialPortDirectionAsync(int portIndex, SerialPortDirection direction, CancellationToken cancellationToken = default);
  }
  ```
- **Bloques de protocolo v2.8 añadidos en `Broadcast.Protocols/Videohub`**:
  - `PROTOCOL PREAMBLE:\nVersion: 2.8\n\n`
  - `END PRELUDE:\n\n`
  - `CONFIGURATION:\nTake Mode: true|false\n\n` (y soporte `Take Mode <idx>: true|false` si el modelo lo reporta por salida)
  - `SERIAL PORT DIRECTIONS:\n0 control\n1 slave\n2 auto\n\n`
- **Endpoints HTTP (`Broadcast.Api`)**:
  - `GET /api/devices/{deviceId}/router-config` (`Viewer`) → `RouterConfigurationSnapshot`
  - `PUT /api/devices/{deviceId}/ports/label` (`Operator`) → `{ direction, index, label, level? }` (`AuditLogs`: `ROUTER_LABEL_SET`)
  - `PUT /api/devices/{deviceId}/router-config/take-mode` (`Admin`) → `{ enabled, outputIndex? }` (`AuditLogs`: `ROUTER_CONFIG_SET`)
  - `PUT /api/devices/{deviceId}/router-config/serial-direction` (`Admin`) → `{ portIndex, direction }` (`AuditLogs`: `ROUTER_CONFIG_SET`)
- **Evento SignalR**: `RouterConfigurationChanged` (`RouterConfigurationChangedEvent`).
- **Confirmación de reglas**: sin `IDevice` monolítica, sin OIDs SNMP literales en `.cs`, sin sockets ni `ITransport` en `Broadcast.Api`, sin romper constructores existentes de `Crosspoint`/`RouterPort`.

## 4. Plan TDD (Red → Green → Refactor)
- [x] **Red**:
  - Ampliar `tests/Broadcast.Tests/VideohubCodecTests.cs` con round-trip puro (cero sockets) de `PROTOCOL PREAMBLE`, `END PRELUDE`, `CONFIGURATION`, `SERIAL PORT DIRECTIONS`.
  - Crear `tests/Broadcast.Tests/VideohubConfigurationTests.cs`:
    - Aserciones ISP: `VideohubDriver` implementa `IRouterControl`, `IRouterLockControl`, `IRouterConfigurationControl`, `ITelemetryProvider`.
    - `FakeTransport`: `SetPortLabelAsync`, `SetTakeModeAsync`, `SetSerialPortDirectionAsync`, rastreo `U`/`O`/`L`, `ForceUnlock ('F')`, `BNC`/`Optical`/`None`.
    - Integración real contra `VideohubTcpSimulator` en puerto efímero `0` verificando dump inicial v2.8 (`END PRELUDE`) y broadcast multi-cliente al renombrar etiqueta y cambiar `Take Mode`.
    - Integración API + SignalR `RouterConfigurationChanged` + `AuditLogs` + RBAC (`Viewer` lee, `Operator` renombra etiquetas, solo `Admin` cambia `Take Mode` y dirección RS-422).
- [x] **Green**: implementar `Core` → `Contracts` → `Protocols` → `Drivers` → `Infrastructure` → `Api` → `Simulators`.
- [x] **Refactor**: 0 warnings; ejecutar `dotnet build` y `dotnet test`.

## 5. Criterios de Aceptación
- [x] `VideohubCodec` codifica y decodifica todos los bloques v2.8 (`PREAMBLE`, `END PRELUDE`, `CONFIGURATION`, `SERIAL PORT DIRECTIONS`, `LABELS`, `ROUTING`, `LOCKS`, `STATUS`).
- [x] `VideohubDriver` expone `IRouterConfigurationControl` e `ITelemetryProvider` y distingue correctamente locks `Unlocked (U)`, `Owned (O)` y `LockedByOther (L)`.
- [x] `VideohubTcpSimulator` replica el handshake v2.8 completo y sincroniza cambios de etiquetas/`Take Mode`/direcciones serie entre múltiples clientes TCP.
- [x] Endpoints REST + SignalR + auditoría + RBAC pasan todos los tests con 0 warnings.
