# Spec: Fase B1 — Blackmagic HyperDeck (`IMediaRecorderControl`, TCP `9993`)

- **Slug**: `proto-phase1-hyperdeck-recorder`
- **Estado**: `done`
- **Fecha**: `2026-12-22`
- **Roadmap**: [evolution-roadmap.md](evolution-roadmap.md)

> [!NOTE]
> **Referencia de protocolo verificada (`AGENTS.md` §3.3)**: **Blackmagic HyperDeck Ethernet Protocol v1.12** sobre TCP puerto `9993`.
> - Terminador de línea `\r\n` (decodificador tolera `\n`).
> - Respuestas de una línea: `<code> <text>\r\n` (`200 ok`, `100 syntax error`, `104 disk full`, `105 no disk`, `106 disk error`, `109 out of range`, `110 no input`, `111 remote control disabled`).
> - Bloques multilínea: cabecera terminada en `:` (`<code> <text>:\r\n`), líneas `key: value\r\n` (o `<id>: <name> <startTc> <duration>` en `205 clips info:`), cierre con línea vacía `\r\n`.
> - Respuestas/notificaciones: `500 connection info:`, `208`/`508 transport info:` (`status`, `speed`, `slot id`, `clip id`, `single clip`, `display timecode`, `timecode`, `video format`, `loop`), `202`/`502 slot info:` (`slot id`, `status`, `volume name`, `recording time`, `video format`), `205 clips info:` (`clip count`, entradas de clip).
> - Comandos cliente: `transport info`, `slot info: slot id: <n>`, `clips get`, `notify: transport: true`, `notify: slot: true`, `play` / `play: speed: <n>`, `stop`, `record` / `record: name: <clip>`, `slot select: slot id: <n>`, `goto: clip id: <n>`.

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
- [x] **Red**:
  - `HyperDeckCodecTests` (puro en memoria, fragmentación byte a byte): bloques `200 ok`, `208 transport info`, `202 slot info`, `205 clips info`, notificaciones `5xx` y errores `1xx`.
  - `HyperDeckDriverTests` (`FakeTransport` + aserciones ISP): verifica que implementa `IMediaRecorderControl` + `ITelemetryProvider` y NO `IRouterControl`/`IAlarmSource`.
  - `HyperDeckSimulatorIntegrationTests`: TCP real contra `HyperDeckTcpSimulator` en puerto `0` (play/record/stop, cambio de slot y caída/reconexión `CONNECTION_LOST`).
  - `HyperDeckApiTests`: endpoints REST, SignalR `MediaRecorderStateChanged`, RBAC (`Viewer` lee, `Operator` controla) y `AuditLogs`.
- [x] **Green**: implementado `Core` → `Contracts` → `Protocols` → `Drivers` → `Infrastructure` → `Api` → `Simulators` → `catalog/` → `web/`.
- [x] **Refactor**: 0 warnings; `dotnet build -c Release` (0W/0E), `dotnet test -c Release --no-build` (**212/212**), `npm run build --prefix web` (exit 0).

## 5. Criterios de Aceptación
- [x] `HyperDeckCodec` es 100 % puro y verificado contra la especificación oficial confirmada.
- [x] `HyperDeckDriver` se conecta a `HyperDeckTcpSimulator` y a hardware real sin tocar `Broadcast.Transports`.
- [x] `MediaRecorderPanel` muestra timecode, estado de transporte, uso de SSD y clips en vivo.
- [x] `dotnet build`, `dotnet test` y `npm run build --prefix web` terminan con código 0.
