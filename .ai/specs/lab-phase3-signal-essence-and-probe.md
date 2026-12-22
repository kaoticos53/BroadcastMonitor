# Spec: Fase 3 — Propagación de Señal Viva (Signal Essence) y Sonda de Señal (Signal Probe)

- **Slug**: `lab-phase3-signal-essence-and-probe`
- **Estado**: `done`
- **Fecha**: `2026-12-22`
- **Roadmap**: [broadcast-lab-roadmap.md](broadcast-lab-roadmap.md)

## 1. Objetivo y No-Objetivos
- **Objetivo**: Permitir saber en tiempo real **qué señal exacta está presente en cada punto, puerto y cable** del sinóptico (origen, formato `1080p50`/`2160p50`, medio `3G-SDI`/`ST 2110`, presencia `Present`/`Bars`/`Black`/`LossOfSignal`, audio, sincronismo y estado Tally), propagando el estado de señal a través de matrices (`Crosspoint`), gateways y fallos aguas arriba (`UPS`/cámara caída), e incorporando una **Sonda de Señal (*Signal Probe*)** interactiva en la UI.
- **No-objetivos**: No analiza vídeo/audio real (bitstream SDI/SMPTE real); modela metadatos operativos (*Signal Essence*) y no modifica `Broadcast.Transports` ni `Broadcast.Protocols`.

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | Enum `SignalPresence` (`Present`, `Bars`, `Black`, `LossOfSignal`, `Degraded`); records `SignalEssence`, `SignalProbeResult`; motor puro `SignalEssenceResolver` (compone `SignalPathTracer` con guarda de ciclos). | Sí (cero dependencias externas) |
| `Broadcast.Contracts` | Interfaz segregada `ISignalSourceProvider` (`GetOutputEssencesAsync`, `SetSimulatedFaultAsync`); evento `SignalEssenceChangedEvent` (`IDomainEvent`). | Sí (solo `Broadcast.Core`) |
| `Broadcast.Transports` | Ninguno. | N/A |
| `Broadcast.Protocols` | Ninguno. | N/A |
| `Broadcast.Drivers` | `Simulation/SimulatedSignalSourceDriver` (`IDeviceDriver`, `ISignalSourceProvider`, `ITelemetryProvider`, `IAlarmSource`) para fuentes virtuales (cámaras, servidor playout, generador de barras/PTP). Emite alarmas `SIGNAL_LOS` / `SYNC_LOST`. | Sí |
| `Broadcast.Infrastructure` | Registro `"SimulatedSignalSource"` en `DriverFactory`; caché thread-safe de `SignalEssence` por `(deviceId, portIndex)` en `InMemoryMonitoringStateStore`. | Sí |
| `Broadcast.Api` | `GET /api/topology/{topologyId}/probe` (`Viewer`), `GET /api/topology/{topologyId}/signals` (`Viewer`), `POST /api/devices/{deviceId}/signal-state` (`Operator` + `AuditLogs`), evento SignalR `SignalEssenceChanged`. | Sí (cero sockets / `ITransport`) |
| `web/` | Tipos/API/SignalR; tarjeta `SignalProbeCard` dentro de `TopologyInspector.tsx`; badges/tooltips de presencia (`1080p50 · LIVE`, `BARS`, `LOS`) en puertos/enlaces de `TopologyView.tsx`; indicador de presencia en ventanas de `MultiviewerWallPanel.tsx` (si Fase 2 está presente). | Sí |

## 3. Contratos, DTOs o Esquema Declarativo
- **`Broadcast.Core/SignalEssence.cs`**:
  - `SignalPresence`: `Present`, `Bars`, `Black`, `LossOfSignal`, `Degraded`.
  - `SignalEssence(string SourceDeviceId, int SourcePortIndex, string SignalName, string VideoFormat, string MediaLabel, SignalPresence Presence, int AudioChannels, double? AudioLevelDbfs, bool SyncLocked, TallyState TallyState, DateTimeOffset UpdatedAt)`.
  - `SignalProbeResult(string TopologyId, string NodeId, int? PortIndex, string Direction, SignalEssence? Essence, IReadOnlyList<SignalTraceHop> PathHops, bool IsImpacted, string? ImpactReason)`.
- **`SignalEssenceResolver` (`Broadcast.Core`, puro y sin E/S)**:
  - `ResolveEdgeSignals(TopologyLayout, deviceStates, sourceEssencesByPort)` → `IReadOnlyDictionary<string, SignalEssence?>`.
  - `ProbePoint(TopologyLayout, deviceStates, sourceEssencesByPort, nodeId, portIndex, isOutputPort, level)` → `SignalProbeResult`.
  - Reglas de propagación:
    - Sigue el rastro aguas arriba usando `Crosspoint` activos por nivel hasta encontrar la fuente raíz (`ISignalSourceProvider` o nodo virtual).
    - Si cualquier nodo intermedio tiene `ConnectionState` `Disconnected`/`Faulted`, alarma `Active` `Critical` o enlace `Power`/`Reference` caído, degrada `Presence` a `LossOfSignal` e indica `IsImpacted = true` y `ImpactReason`.
    - Termina limpiamente ante ciclos en *tie-lines* bidireccionales.
- **Endpoints HTTP**:
  - `GET /api/topology/{topologyId}/signals` (`Viewer`) → mapa de `edgeId → SignalEssence` y resumen de estado por puerto.
  - `GET /api/topology/{topologyId}/probe?nodeId={id}&portIndex={n}&direction={in|out}&level={Video}` (`Viewer`) → `SignalProbeResult`.
  - `POST /api/devices/{deviceId}/signal-state` (`Operator`) → `{ portIndex, presence, syncLocked }` sobre `ISignalSourceProvider`.
- **Confirmación de reglas**: sin `IDevice` monolítica, sin OIDs SNMP literales en `.cs`, sin sockets ni `ITransport` en `Broadcast.Api`.

## 4. Plan TDD (Red → Green → Refactor)
- [x] **Red**:
  - `tests/Broadcast.Tests/SignalEssenceResolverTests.cs`: resolución directa 1-hop, multi-hop (`CAM-1 → Videohub → SW-P-08 → NMOS → TX`), cambio de crosspoint redirige la señal instantáneamente, `LOS` en cámara y fallo en `UPS` degradan la sonda aguas abajo a `LossOfSignal`, ciclos bidireccionales terminan sin bucle infinito.
  - `tests/Broadcast.Tests/SignalProbeApiTests.cs`: endpoints `/signals`, `/probe`, `/signal-state`, alarmas `SIGNAL_LOS`/`SYNC_LOST` al simular fallo, RBAC (`Viewer`/`Operator`) y difusión SignalR `SignalEssenceChanged`.
- [x] **Green**: implementar `Core` → `Contracts` → `Drivers` → `Infrastructure` → `Api` → `web/`.
- [x] **Refactor**: 0 warnings; ejecutar `dotnet build`, `dotnet test` y `npm run build --prefix web`.

## 5. Criterios de Aceptación
- [x] Hacer clic en cualquier puerto o enlace de `Signal Flow` muestra la tarjeta *Signal Probe* con nombre de señal, origen real, formato, audio, sync, presencia y cadena completa de saltos.
- [x] Al conmutar un crosspoint (desde Matriz XY, Botonera virtual o simulador), la señal mostrada en la sonda se actualiza en tiempo real vía SignalR.
- [x] Al activar `LOS` en una cámara virtual o simular fallo de UPS, los puntos afectados muestran `LossOfSignal` y levantan alarma `SIGNAL_LOS`.
- [x] `dotnet build`, `dotnet test` y `npm run build --prefix web` terminan con código 0.
