# Spec: NMOS avanzado (desconexión IS-05 y suscripciones WebSocket IS-04 v1.3)

- **Slug**: `phase4-nmos-advanced`
- **Estado**: `done`
- **Fecha**: `2026-12-20`

## 1. Objetivo y No-Objetivos
- **Objetivo**: Completar la paridad de producción de `NmosRouterDriver`:
  1. Desconexión explícita de receivers IS-05 (`PATCH /staged` con `sender_id: null`, `master_enable: false`, `activate_immediate`, `transport_file: { data: null, type: null }`) y comando `"disconnect"`.
  2. Suscripciones WebSocket IS-04 v1.3 (`POST /x-nmos/query/v1.3/subscriptions` para `/devices`, `/senders`, `/receivers`) con procesamiento de *grains* (`pre`/`post`) en tiempo real y fallback automático a polling (`IPollingScheduler`) si el registry no soporta suscripciones o si el WebSocket se desconecta.
- **No-objetivos**:
  - Sin cambios en `Broadcast.Api` ni `web/` (los eventos `RouterInventoryChangedEvent`, `CrosspointChangedEvent` y `ParameterChangedEvent` ya fluyen por SignalR).
  - Sin servidor WebSocket en `NmosHttpSimulator` (validado con `IWebSocketClientFactory` fake en memoria).

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | Sin cambios. | Sí |
| `Broadcast.Contracts` | `PostAsync` (default interface method) en `IHttpRestTransport.cs`; nuevo `IWebSocketClient.cs` (`IWebSocketConnection`, `IWebSocketClientFactory`). | Sí (solo `Broadcast.Core`) |
| `Broadcast.Transports` | Nuevo `WebSocketClientFactory.cs` sobre `System.Net.WebSockets.ClientWebSocket`. | Sí |
| `Broadcast.Protocols` | Modelos de suscripción y *grains* en `NmosModels.cs`; `CreateDisconnectRequest`, `SerializeSubscriptionRequest`, `DeserializeSubscriptionResponse`, `DeserializeGrainEnvelope`, `DeserializeElement<T>` en `NmosJsonCodec.cs`. | Sí (puro, sin red ni E/S) |
| `Broadcast.Drivers` | `DisconnectReceiverAsync`, comando `"disconnect"`, `IsWebSocketActive` y suscripciones WS con fallback automático a polling en `NmosRouterDriver.cs`. | Sí (sin referencia a `Transports`) |
| `Broadcast.Infrastructure` | `DriverFactory.cs` lee `"enableWebSocket"` (default `true`) e inyecta `WebSocketClientFactory`. | Sí |
| `Broadcast.Api` / `web/` | Sin cambios. | Sí |

## 3. Contratos, DTOs o Esquema Declarativo
- `IHttpRestTransport.PostAsync(...)` (default method sobre `SendAsync("POST", ...)`).
- `IWebSocketConnection` / `IWebSocketClientFactory`.
- IS-04 v1.3: `NmosSubscriptionRequest`, `NmosSubscriptionResponse`, `NmosGrainEnvelope`, `NmosGrainPayload`, `NmosGrainChange`.
- IS-05 v1.1: `CreateDisconnectRequest()` → `sender_id: null, master_enable: false, activation: { mode: "activate_immediate", requested_time: null }, transport_file: { data: null, type: null }`.
- Confirmar: sin `IDevice` monolítica, sin OIDs SNMP literales en `.cs`, sin sockets/`ITransport` en `Broadcast.Api`.

## 4. Plan TDD (Red → Green → Refactor)
- [x] **Red**: `NmosJsonCodecTests` (disconnect payload + subscription/grain codec) y `NmosAdvancedTests` (`DisconnectReceiverAsync`, grains WS en vivo, fallback automático a polling en HTTP 404 y en caída WS).
- [x] **Green**: `NmosRouterDriver` + `DriverFactory`.
- [x] **Refactor**: 0 advertencias, `dotnet build`, `dotnet test` y auditoría de dependencias.

## 5. Criterios de Aceptación
- [x] `DisconnectReceiverAsync` envía `PATCH /staged` con `master_enable: false` y elimina el crosspoint activo.
- [x] Los *grains* WebSocket actualizan inventario/crosspoints en vivo y hacen fallback automático a polling ante 404 o caída.
- [x] `Broadcast.Api` y `web/` permanecen sin cambios; `Broadcast.Drivers` sin referencia a `Broadcast.Transports`.
- [x] `dotnet build` y `dotnet test` finalizan con código 0, 0 advertencias y 0 fallos.
