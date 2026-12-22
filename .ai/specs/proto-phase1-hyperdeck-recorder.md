# Spec: Fase B1 — Blackmagic HyperDeck (`IMediaRecorderControl`, TCP `9993`)

- **Slug**: `proto-phase1-hyperdeck-recorder`
- **Estado**: `draft`
- **Fecha**: `2026-12-22`
- **Roadmap**: [evolution-roadmap.md](evolution-roadmap.md)

> [!IMPORTANT]
> **Regla `AGENTS.md` §3.3 (prohibido inventar protocolos propietarios)**: antes de pasar este plan a `approved` e implementar el codec, confirmar y enlazar la especificación oficial del **Blackmagic HyperDeck Ethernet Protocol** (puerto TCP `9993`: framing, códigos `2xx`/`5xx`, comandos `transport info`, `slot info`, `clips get`, `play`, `stop`, `record`, `slot select`, `goto: clip id`, `notify`).

## 1. Objetivo y No-Objetivos
- **Objetivo**: Integrar grabadores/reproductores **Blackmagic HyperDeck** sobre TCP `9993` con la nueva capacidad segregada `IMediaRecorderControl`, codec puro, simulador TCP fiel, ficha de catálogo y panel UI **`MediaRecorderPanel`**.
- **No-objetivos**: No incluye transferencia de ficheros FTP/SMB ni descarga de proxies de vídeo.

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | `MediaTransportStatus` (`Stopped`, `Play`, `Record`, `Preview`, `Forward`, `Rewind`), `StorageSlotInfo`, `MediaClipInfo`, `MediaRecorderState`. | Sí (cero dependencias externas) |
| `Broadcast.Contracts` | Interfaz segregada `IMediaRecorderControl` (`GetStateAsync`, `PlayAsync`, `StopAsync`, `RecordAsync`, `SelectSlotAsync`, `SelectClipAsync`) y `MediaRecorderStateChangedEvent` (`IDomainEvent`). | Sí (solo `Broadcast.Core`) |
| `Broadcast.Transports` | Ninguno (reutiliza `TcpTransport`). | N/A |
| `Broadcast.Protocols` | `HyperDeck/HyperDeckModels.cs` y `HyperDeck/HyperDeckCodec.cs` (`IProtocolCodec<HyperDeckMessage>`, puro en memoria, framing `\r\n\r\n`). | Sí (cero sockets/E/S) |
| `Broadcast.Drivers` | `HyperDeck/HyperDeckDriver.cs` (`IDeviceDriver`, `IMediaRecorderControl`, `ITelemetryProvider`, reconexión y alarma `CONNECTION_LOST`). | Sí |
| `Broadcast.Infrastructure` | Registro dinámico `"HyperDeck"` en `DriverFactory`, capacidad `"MediaRecorderControl"` en `InMemoryDeviceRegistry`, caché en `InMemoryMonitoringStateStore`. | Sí |
| `Broadcast.Api` | `GET /api/devices/{id}/recorder` (`Viewer`), `POST /api/devices/{id}/recorder/{play|stop|record|slot|clip}` (`Operator`, `AuditLogs`: `RECORDER_CMD`), SignalR `MediaRecorderStateChanged`. | Sí (cero sockets / `ITransport`) |
| `tools/Broadcast.Simulators` | `HyperDeckTcpSimulator` (TCP `9993`), preset `hyperdeck-hd-pro` y soporte opcional en `SimulatorHostManager`. | Sí (solo `Broadcast.Protocols`) |
| `catalog/` | Ficha declarativa `catalog/bmd-hyperdeck-studio-hd-pro.json`. | N/A |
| `web/` | `MediaRecorderPanel.tsx` (timecode grande, botones REC/PLAY/STOP, barras de uso de Slots SSD 1/2 y selector de clips), tipos/API/SignalR. | Sí |

## 3. Contratos, DTOs o Esquema Declarativo
- **`IMediaRecorderControl` (`Broadcast.Contracts`)**:
  - `GetStateAsync(ct)` → `Task<MediaRecorderState>`
  - `PlayAsync(int? speed = null, CancellationToken ct = default)`
  - `StopAsync(CancellationToken ct = default)`
  - `RecordAsync(string? clipName = null, CancellationToken ct = default)`
  - `SelectSlotAsync(int slotId, CancellationToken ct = default)`
  - `SelectClipAsync(int clipId, CancellationToken ct = default)`
- **Evento SignalR**: `MediaRecorderStateChanged`.
- **Confirmación de reglas**: sin `IDevice` monolítica, sin OIDs SNMP literales en `.cs`, sin sockets en `Broadcast.Api`.

## 4. Plan TDD (Red → Green → Refactor)
- [ ] **Red**:
  - `HyperDeckCodecTests` (puro en memoria, fragmentación byte a byte): bloques `200 ok`, `208 transport info`, `202 slot info`, `205 clips info`, notificaciones `5xx` y errores `1xx`.
  - `HyperDeckDriverTests` (`FakeTransport` + aserciones ISP): verifica que implementa `IMediaRecorderControl` + `ITelemetryProvider` y NO `IRouterControl`/`IAlarmSource`.
  - `HyperDeckSimulatorIntegrationTests`: TCP real contra `HyperDeckTcpSimulator` en puerto `0` (play/record/stop, cambio de slot y caída/reconexión `CONNECTION_LOST`).
  - `HyperDeckApiTests`: endpoints REST, SignalR `MediaRecorderStateChanged`, RBAC (`Viewer` lee, `Operator` controla) y `AuditLogs`.
- [ ] **Green**: implementar `Core` → `Contracts` → `Protocols` → `Drivers` → `Infrastructure` → `Api` → `Simulators` → `catalog/` → `web/`.
- [ ] **Refactor**: 0 warnings; ejecutar `dotnet build`, `dotnet test` y `npm run build --prefix web`.

## 5. Criterios de Aceptación
- [ ] `HyperDeckCodec` es 100 % puro y verificado contra la especificación oficial confirmada.
- [ ] `HyperDeckDriver` se conecta a `HyperDeckTcpSimulator` y a hardware real sin tocar `Broadcast.Transports`.
- [ ] `MediaRecorderPanel` muestra timecode, estado de transporte, uso de SSD y clips en vivo.
- [ ] `dotnet build`, `dotnet test` y `npm run build --prefix web` terminan con código 0.
