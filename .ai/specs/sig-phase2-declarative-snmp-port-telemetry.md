# Spec: Vínculo Declarativo de Telemetría SNMP/Driver a Puertos

- **Slug**: `sig-phase2-declarative-snmp-port-telemetry`
- **Estado**: `draft`
- **Fecha**: `2026-12-23`

## 1. Objetivo y No-Objetivos
- **Objetivo**:
  - Vincular parámetros y alarmas obtenidos por **SNMP** (vía perfiles JSON declarativos en `/profiles/*.json`) y por drivers nativos (`VideohubDriver`, `SimulatedVideohubDriver`, `HyperDeckDriver`) a puertos físicos concretos (`PortIndex`, `PortDirection`, `Category`).
  - Construir en `Broadcast.Core` un snapshot técnico unificado por puerto (`PortTechnicalSnapshot`) que combine: identidad/etiqueta trazada (**SIG-1**), `SignalEssence`, métricas locales del puerto, alarmas activas y **herencia automática de métricas del origen trazado** cuando un puerto intermedio no dispone de sensores propios.
  - Exponer `GET /api/topology/{topologyId}/port-telemetry` listo para alimentar el popover de hover (**SIG-3**) sin acoplar `Broadcast.Api` a sockets ni a `ITransport`.
- **No-objetivos**:
  - Inventar OIDs propietarios de fabricantes (prohibido por `AGENTS.md`). El perfil de sonda broadcast de laboratorio usará únicamente la rama RFC 5612 experimental/documentación (`32473`, igual que `profiles/windows-lhm.json`) hasta que el usuario aporte MIBs reales de un fabricante concreto.
  - Popover visual en el navegador (cubierto en **SIG-3**).

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | Extensión retrocompatible de `Parameter.cs` (`PortIndex`, `PortDirection`, `Category`) y nuevo `PortTelemetry.cs` (`PortTechnicalMetric`, `PortTechnicalSnapshot`, `PortTechnicalSnapshotBuilder` puro). | Sí (solo BCL) |
| `Broadcast.Contracts` | Sin cambios obligatorios (reutiliza `IMonitoringStateStore`, `ITopologyRepository`, `IPortLabelRepository`, `IDeviceCatalogProvider`). | Sí |
| `Broadcast.Transports` | Sin cambios. | N/A |
| `Broadcast.Protocols` | `Snmp/SnmpProfileModels.cs` (`PortIndex`, `PortDirection`, `PortIndexOffset`, `Category` opcionales en `SnmpMetricDefinition`) y `Snmp/SnmpProfileMapper.cs` (asignación de `PortIndex` tanto en `Get` como en `Walk` a partir del sufijo numérico del OID + `PortIndexOffset`). | Sí (puro, sin sockets ni OIDs) |
| `Broadcast.Drivers` | Etiquetar con `PortIndex`/`PortDirection`/`Category` los parámetros nativos por puerto que ya emiten `SimulatedVideohubDriver`, `VideohubDriver` y `HyperDeckDriver`. | Sí |
| `Broadcast.Infrastructure` | Sin cambios de esquema SQLite (los parámetros viven en `IMonitoringStateStore` y el perfil se carga por `SnmpProfileLoader`). | Sí |
| `Broadcast.Api` | Nuevo endpoint `GET /api/topology/{topologyId}/port-telemetry` (`Viewer`) en `MonitoringEndpoints.cs` + DTOs en `Models/ApiDtos.cs`. | Sí (0 sockets en API) |
| `profiles/` | Anotar `profiles/switch-ifmib.json` (`portIndexOffset: -1`, `category: "Network"`) y añadir perfil genérico de laboratorio `profiles/lab-sdi-sfp-probe.json` (solo rama RFC 5612 `32473`). | Sí (0 OIDs en `.cs`) |
| `web/` | Sin cambios en esta fase (reservado para **SIG-3**). | N/A |

## 3. Contratos, DTOs o Esquema Declarativo

### `Broadcast.Core/Parameter.cs` (retrocompatible)
```csharp
public sealed record Parameter(
    string DeviceId,
    string Id,
    string Name,
    object? Value,
    DateTimeOffset Timestamp,
    string? Unit = null,
    bool IsValid = true,
    int? PortIndex = null,
    RouterPortDirection? PortDirection = null,
    string? Category = null);
```

### `Broadcast.Core/PortTelemetry.cs`
```csharp
public sealed record PortTechnicalMetric(
    string Id,
    string Name,
    string Category,
    string ValueText,
    string? Unit,
    string SourceDeviceId,
    bool IsInheritedFromUpstream,
    DateTimeOffset Timestamp,
    bool IsValid = true);

public sealed record PortTechnicalSnapshot(
    string TopologyId,
    string NodeId,
    int PortIndex,
    string Direction,
    string Level,
    ResolvedPortLabel? Label,
    PortMediaType? MediaType,
    PortHardwareStatus? HardwareStatus,
    SerialPortDirection? SerialDirection,
    SignalEssence? Essence,
    IReadOnlyList<PortTechnicalMetric> Metrics,
    IReadOnlyList<SignalTraceHop> PathHops,
    IReadOnlyList<Alarm> ActiveAlarms,
    bool IsImpacted,
    string? ImpactReason);
```
- **`PortTechnicalSnapshotBuilder.Build(...)`**:
  1. Resuelve `ResolvedPortLabel` (**SIG-1**) y `SignalProbeResult` (`SignalEssenceResolver.ProbePoint`).
  2. Recoge `Parameter`s del propio dispositivo que coincidan con `(PortIndex, PortDirection)` (o `PortDirection == null`), marcando `IsInheritedFromUpstream = false`.
  3. Si faltan métricas de señal/físicas locales (`Signal`, `Optical`, `Audio`, `Sync`) y existe ruta aguas arriba (`PathHops`), recorre los saltos hacia el origen recopilando métricas del primer dispositivo que las reporte (o del origen final), marcándolas con `IsInheritedFromUpstream = true` y `SourceDeviceId` real.
  4. Incluye alarmas activas del puerto/dispositivo (y origen impactado si `IsImpacted`).

### `Broadcast.Protocols/Snmp/SnmpProfileModels.cs` & `profiles/*.json`
Campos opcionales en `SnmpMetricDefinition`:
```json
{
  "id": "if_oper_status",
  "name": "Interface Operational Status",
  "oid": "<OID en JSON>",
  "mode": "walk",
  "dataType": "enum",
  "portIndexOffset": -1,
  "category": "Network"
}
```
- `portIndex`: índice 0-based explícito para métricas `get` (p. ej. `0` = primer puerto).
- `portDirection`: `"Input"` | `"Output"` opcional (si se omite, aplica a ambos sentidos del índice).
- `portIndexOffset`: desplazamiento aplicado al último segmento numérico del sufijo `walk` (p. ej. `-1` para convertir `ifIndex` 1-based de RFC 2863 a puerto 0-based). Si el resultado es `< 0`, se deja `PortIndex = null`.
- `category`: `"Signal"` | `"Optical"` | `"Audio"` | `"Sync"` | `"Network"` | `"Hardware"` | `"Transport"`.

### `Broadcast.Api`
- `GET /api/topology/{topologyId}/port-telemetry?nodeId={id}&portIndex={n}&direction={in|out}&level={Video}` (`Viewer`):
  - Lee únicamente estado en memoria (`IMonitoringStateStore`), `ITopologyRepository`, `IPortLabelRepository` y `IDeviceCatalogProvider`.
  - Devuelve `404` si la topología no existe; `400` si faltan `nodeId` o `portIndex` válidos; `200 OK` con `PortTechnicalSnapshot`.

### Conformidad con `AGENTS.md`
- **0 OIDs SNMP literales** en `src/**/*.cs` (verificado con grep `1\.3\.6\.1`).
- **0 sockets / `ITransport`** en `Broadcast.Api`.
- Sin `IDevice` monolítica.

## 4. Plan TDD (Red → Green → Refactor)
- [ ] **Red**:
  - `SnmpProfileMapperTests`:
    - `walk` con `portIndexOffset: -1` mapea sufijo `.1` → `PortIndex = 0`, `.4` → `PortIndex = 3` y preserva `Category`.
    - `get` con `portIndex: 0`, `portDirection: Output`, `category: "Optical"` asigna los metadatos exactos.
    - Sufijo no numérico o índice resultante `< 0` deja `PortIndex = null` sin lanzar excepción.
  - `PortTechnicalSnapshotBuilderTests`:
    - Prioriza métricas locales del puerto sobre heredadas.
    - Hereda métricas `Optical`/`Signal` desde el dispositivo origen aguas arriba cuando el router intermedio no tiene sensores propios (`IsInheritedFromUpstream == true`, `SourceDeviceId` correcto).
    - Adjunta alarmas activas y degrada presencia a `LossOfSignal` cuando `IsImpacted == true`.
  - `PortTelemetryEndpointTests` (`WebApplicationFactory<Program>`):
    - `200 OK` con `PortTechnicalSnapshot` completo (etiqueta trazada + `SignalEssence` + métricas SNMP/driver) y `400`/`404` en entradas inválidas.
- [ ] **Green**: implementar `Parameter` → `PortTelemetry` → `SnmpProfileModels`/`SnmpProfileMapper` → `profiles/` → `Drivers` → `MonitoringEndpoints`.
- [ ] **Refactor**: extraer helper común de parseo de sufijo numérico en `SnmpProfileMapper`, mantener `0 warnings` y ejecutar auditoría `OIDs=0 ApiSockets=0`.

## 5. Criterios de Aceptación
- [ ] `switch-ifmib.json` y `lab-sdi-sfp-probe.json` validan como JSON UTF-8 sin BOM y mapean métricas a puertos 0-based sin una sola cadena OID en `.cs`.
- [ ] `GET /api/topology/{topologyId}/port-telemetry` devuelve telemetría local y heredada aguas arriba en una sola petición sin abrir sockets desde la API.
- [ ] Retrocompatibilidad total con `Parameter` existente (todos los tests previos siguen en verde sin cambios forzosos).
- [ ] `dotnet build -c Release BroadcastMonitor.sln`, `dotnet test -c Release BroadcastMonitor.sln --no-build` y auditoría `AGENTS.md` (`OIDs=0 ApiSockets=0`) pasan con éxito.
