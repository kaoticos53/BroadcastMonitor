# Sesión 2026-12-23 — Fase SIG-2: Telemetría SNMP/Driver Declarativa por Puerto

## Objetivo
Hacer commit de **SIG-1** (`747fcd5`) e implementar `.ai/specs/sig-phase2-declarative-snmp-port-telemetry.md` siguiendo SDD + TDD y las reglas de `AGENTS.md`.

## Cambios Clave
- **Commit SIG-1**: `747fcd5` (`feat(signals): implement SIG-1 port aliases and upstream label tracing`).
- **`Broadcast.Core/Parameter.cs` + `PortTelemetry.cs`**: campos opcionales retrocompatibles `PortIndex`, `PortDirection`, `Category` en `Parameter`; `PortTechnicalMetric`, `PortTechnicalSnapshot` y `PortTechnicalSnapshotBuilder` (métricas locales + herencia de señal/físicas aguas arriba, alarmas activas, `RS-422` siempre `Rs422` y `HardwareStatus=null`, inclusión garantizada del puerto consultado en `SignalLabelResolver`).
- **`Broadcast.Protocols/Snmp`**: `portIndex`, `portDirection`, `portIndexOffset`, `category` en `SnmpMetricDefinition` y resolución segura de sufijo `walk` en `SnmpProfileMapper` (sin OIDs en `.cs`).
- **`profiles/`**: anotado `switch-ifmib.json` (`portIndexOffset: -1`, `category: "Network"`) y creado `lab-sdi-sfp-probe.json` (rama RFC 5612 `32473`, sin inventar OIDs propietarios).
- **`Broadcast.Drivers`**: etiquetados parámetros nativos de `SimulatedSignalSourceDriver`, `HyperDeckDriver`, `VideohubDriver` y `SimulatedVideohubDriver`.
- **`Broadcast.Api/Endpoints/MonitoringEndpoints.cs`**: `GET /api/topology/{topologyId}/port-telemetry` (`Viewer`, `400`/`404`, carga también parámetros cacheados de nodos sin driver activo).
- **Tests**: `SnmpPortTelemetryMappingTests.cs`, `PortTechnicalSnapshotBuilderTests.cs`, `PortTelemetryEndpointTests.cs`.

## Verificación
- `dotnet build -c Release BroadcastMonitor.sln`: **0 advertencias, 0 errores**.
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: **249/249 superadas** (0 fallidas, 0 omitidas).
- `profiles/*.json`: UTF-8 sin BOM y JSON válido.
- Auditoría `AGENTS.md`: `OIDs=0 ApiSockets=0`.

## Siguiente Paso
- Hacer commit de **SIG-2** y continuar con **SIG-3** (`.ai/specs/sig-phase3-port-technical-hover-popover.md`).
