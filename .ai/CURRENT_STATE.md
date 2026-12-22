# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-22
- **Rama / HEAD base**: `master` (`be16886` — **Fases A1, A2 y A3** commiteadas; **Fase B1 HyperDeck** completa y verificada, pendiente de commit)
- **Estado general**: **Track A completo (A1–A3)**, **Fase B1 (Blackmagic HyperDeck)**, **Roadmap Videohub (VH-1..VH-3)**, **Broadcast Studio Lab (1–4)** y **Signal Flow Topology** están **completos y verificados**.

## Última Verificación Conocida
- `dotnet build -c Release BroadcastMonitor.sln`: **0 advertencias, 0 errores** (9 proyectos). *Nota: `bin/Debug` bloqueado por instancia externa de `Broadcast.Api`.*
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: **212/212 superadas** (0 fallidas, 0 omitidas).
- `npm run build --prefix web`: **exit 0** (`tsc -b && vite build`).
- Auditoría `AGENTS.md`: **0** OIDs SNMP literales (`1.3.6.1`) en `src/`, **0** sockets/`ITransport` en `src/Broadcast.Api`.

## Capacidades Implementadas Recientemente
- **B1 (Blackmagic HyperDeck Ethernet Protocol v1.12, TCP `9993`)**:
  - `Broadcast.Core/MediaRecorder.cs`: `MediaTransportStatus`, `StorageSlotInfo`, `MediaClipInfo`, `MediaRecorderState`.
  - `Broadcast.Contracts`: `IMediaRecorderControl` (ISP), `MediaRecorderStateChangedEvent`, `IMonitoringStateStore.GetMediaRecorderState`.
  - `Broadcast.Protocols/HyperDeck`: `HyperDeckModels`, `HyperDeckCodec` puro (framing `\r\n`/`\r\n\r\n`, códigos `500`/`200`/`202`/`205`/`208`/`502`/`508`/`1xx`).
  - `Broadcast.Drivers/HyperDeck/HyperDeckDriver.cs`: `IDeviceDriver` + `IMediaRecorderControl` + `ITelemetryProvider`, notificaciones async out-of-band, reconexión y alarma `CONNECTION_LOST`.
  - `Broadcast.Infrastructure`: registro `"HyperDeck"` en `DriverFactory`, capacidad `"MediaRecorderControl"` en `InMemoryDeviceRegistry`, caché en `InMemoryMonitoringStateStore`.
  - `Broadcast.Api`: `MediaRecorderEndpoints` (`/api/devices/{id}/recorder/{play|stop|record|slot|clip}`, RBAC `Viewer`/`Operator`, `AuditLogs`: `RECORDER_CMD`), SignalR `MediaRecorderStateChanged`.
  - `tools/Broadcast.Simulators`: `HyperDeckTcpSimulator`, preset `hyperdeck-hd-pro`, integración en `SimulatorHostManager`.
  - `catalog/bmd-hyperdeck-studio-hd-pro.json` (UTF-8 sin BOM, 9 puertos, 4 operaciones).
  - `web/`: `MediaRecorderPanel.tsx` (timecode grande, REC/PLAY/STOP, selector velocidad, barras SSD Slot 1/2, selector de clips) + integración en `App.tsx`/`useMonitoringHub.ts`/`apiClient.ts`.
- **Stack previo**: A1–A3, VH-1..VH-3, SW-P-08, TSL UMD v3.1/v5.0, AMWA NMOS IS-04/05, SNMP declarativo, `Virtual Studio`, `Signal Probe`, `Studio Lab`, 22 fichas de catálogo y 5 perfiles SNMP.

## Próximos Pasos Candidatos
1. Hacer commit atómico de **Fase B1** (`proto-phase1-hyperdeck-recorder`).
2. Continuar con **Track B** (**B2 SNMP Traps / Ember+**, **B3 Alerting & Correlación**), **Track C** (**C1 MCR Wall**, **C2 Menú contextual Signal Flow**) o **Track D** (**D1 Vitest**, **D2 Code-Splitting**).
