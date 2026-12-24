# Spec: Protocolo Kroma/AEQ PRTP y Panel Virtual de Intercom

- **Slug**: `kroma-prtp-intercom`
- **Estado**: `done`
- **Fecha**: `2026-12-23`

## 1. Objetivo y No-Objetivos
- **Objetivo**:
  - Implementar el protocolo **Kroma PRTP** (UDP puerto `8087`, trama 268 bytes `0xAA`, canal de control en banda con byte-stuffing `0xFE`/`0xFF` y CRC-8 `0x8D`, y codec de audio **K.711** de 12 bits @ 8333 Hz) como un equipo estándar más en `BroadcastMonitor`.
  - Exponer la capacidad segregada `IIntercomPanelControl` (ISP), un simulador `PrtpUdpSimulator`, ficha de catálogo `/catalog/kroma-prtp-intercom.json`, endpoints `/api/devices/{id}/intercom*` (incluyendo stream de audio PCM por WebSocket) y un **Panel Virtual de Intercom** en React con teclas, LEDs rojo/verde (fijo/parpadeante) y escucha de audio en vivo vía Web Audio API.
- **No-objetivos**:
  - No se implementa Speex WB (no soportado por matrices Kroma/ConeXia antiguas y sin canal de control PRTP).
  - No se modifica `IDeviceDriver` ni se acopla `Broadcast.Api` a sockets UDP.

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | `Intercom.cs` (`IntercomLedState`, `IntercomKeyState`, `IntercomPanelState`). | Sí |
| `Broadcast.Contracts` | `IIntercomPanelControl.cs`, `Events/IntercomStateChangedEvent.cs`. | Sí |
| `Broadcast.Transports` | Sin cambios (reutiliza `UdpTransport`). | N/A |
| `Broadcast.Protocols` | `Prtp/K711AudioCodec.cs`, `Prtp/PrtpModels.cs`, `Prtp/PrtpCodec.cs` (100 % puros). | Sí |
| `Broadcast.Drivers` | `Prtp/PrtpIntercomDriver.cs` (`IDeviceDriver`, `IIntercomPanelControl`, `ITelemetryProvider`). | Sí |
| `Broadcast.Infrastructure` | Registro `"Prtp"` en `DriverFactory.cs`, estado en `InMemoryMonitoringStateStore.cs`. | Sí |
| `Broadcast.Api` | `Endpoints/IntercomEndpoints.cs`, `EventBusBridgeService.cs`, `MonitoringHubEvents.cs`, `Program.cs`. | Sí |
| `tools/` & `catalog/` | `PrtpUdpSimulator.cs`, preset `kroma-tp5024`, `catalog/kroma-prtp-intercom.json`. | Sí |
| `web/` | `IntercomPanelView.tsx`, integración en `App.tsx`/`VirtualStudioView.tsx`/`DeviceConfigModal.tsx`. | Sí |

## 3. Plan TDD (Red → Green → Refactor)
- [x] **Red**: `PrtpProtocolAndDriverTests.cs` (CRC-8, byte-stuffing, K.711 round-trip, ping/sync/info LEDs/labels, `FakeTransport` driver ISP + `SetKeyAsync`, API `/api/devices/{id}/intercom`).
- [x] **Green**: Implementación por capas.
- [x] **Refactor**: 0 warnings, `dotnet build`, `dotnet test`, `npm test --prefix web`, `npm run build --prefix web`.
