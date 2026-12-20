# Spec: AMWA NMOS (IS-04 v1.3 Discovery & Query + IS-05 v1.1 Connection Management)

- **Slug**: `nmos-is04-is05`
- **Estado**: `done`
- **Fecha**: `2026-12-20`

## 1. Objetivo y No-Objetivos
- **Objetivo**: Controlar y monitorizar flujos IP (SMPTE ST 2110) expuestos mediante AMWA NMOS IS-04 v1.3 (Query API) e IS-05 v1.1 (Connection Management API) como una matriz `IRouterControl` más dentro de `BroadcastMonitor`, sin añadir lógica específica de NMOS en `Broadcast.Api` ni en `web/`.
- **No-objetivos**:
  - No implementar un servidor de registro IS-04 (Node/Registration API).
  - No implementar suscripciones WebSocket de IS-04 Query API (se usa polling ligero con `IPollingScheduler`).
  - No añadir ramas `if (device is NmosRouterDriver)` ni cambios en `Broadcast.Api` o `web/`.
  - No clonar repositorios de referencia innecesarios en `_ref/` (esquemas oficiales IS-04 v1.3 e IS-05 v1.1 ya verificados).

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | Sin cambios (reutiliza `Device`, `RouterPort`, `Crosspoint`, `Parameter`, `Alarm`, `Command`, `ConnectionState`). | Sí |
| `Broadcast.Contracts` | `IHttpRestTransport.cs` (`HttpRestResponse`, `IHttpRestTransport : ITransport`) y `Events/RouterInventoryChangedEvent.cs`. | Sí (solo `Broadcast.Core`) |
| `Broadcast.Transports` | `HttpRestTransportOptions` en `TransportOptions.cs` y `HttpRestTransport.cs` basado en `HttpClient` con timeouts explícitos, `CancellationToken`, cabeceras configurables e inyección opcional de `HttpMessageHandler`. | Sí (solo `Core` y `Contracts`) |
| `Broadcast.Protocols` | `Nmos/NmosModels.cs` (DTOs IS-04 v1.3 e IS-05 v1.1) y `Nmos/NmosJsonCodec.cs` (`IProtocolCodec<NmosReceiverStageRequest>`, puro sin red ni E/S). | Sí (solo `Core` y `Contracts`) |
| `Broadcast.Drivers` | `Nmos/NmosRouterDriver.cs` (`IDeviceDriver`, `IRouterControl`) ensamblando `IHttpRestTransport` + `NmosJsonCodec` + `IEventBus` + `IPollingScheduler?`. | Sí (sin referencia a `Transports`) |
| `Broadcast.Infrastructure` | Registro dinámico `"Nmos"` en `Runtime/DriverFactory.cs` con parseo de `SettingsJson` (`scheme`, `apiVersion`/`queryApiVersion`, `connectionApiVersion`, `pollIntervalSeconds`, `timeoutSeconds`, `authorization`). | Sí |
| `Broadcast.Api` | Sin cambios (`DriverFactory.SupportedDriverTypes` y `IRouterControl` lo exponen dinámicamente). | Sí |
| `docs/` | `docs/DRIVERS_BACKLOG.md` con `nmos-is04-is05` marcado como `done`. | Sí |
| `web/` | Sin cambios (`DeviceConfigModal` y `RouterMatrixPanel` operan dinámicamente). | Sí |

## 3. Contratos, DTOs o Esquema Declarativo
- **Transporte**: `IHttpRestTransport : ITransport` (`BaseUri`, `GetAsync`, `PatchAsync`, `SendAsync`) y `HttpRestResponse` (`StatusCode`, `Body`, `ContentType`, `Headers`, `IsSuccessStatusCode`, `EnsureSuccessStatusCode`).
- **Evento**: `RouterInventoryChangedEvent(DeviceId, Ports, OccurredAt) : IDomainEvent`.
- **IS-04 v1.3 Query API**: `GET /x-nmos/query/{apiVersion}/{nodes|devices|senders|receivers}` con `id`, `label`, `description`, `format`, `manifest_href`, `controls` (`urn:x-nmos:control:sr-ctrl/v1.1`) y `subscription`.
- **IS-05 v1.1 Connection API**:
  - `GET {sender.manifest_href}` o fallback `GET {senderSrCtrl}single/senders/{id}/transportfile`.
  - `PATCH {receiverSrCtrl}single/receivers/{id}/staged` con `sender_id`, `master_enable: true`, `activation: { mode: "activate_immediate", requested_time: null }`, `transport_file: { data, type: "application/sdp" }`.
  - Deserialización de respuestas `/active` y `/staged` (`NmosReceiverConnectionState`).
- **Confirmación de prohibiciones**: sin `IDevice` monolítica, sin OIDs SNMP en `.cs`, sin sockets/`ITransport` en `Broadcast.Api`.

## 4. Plan TDD (Red → Green → Refactor)
- [x] **Red**: `NmosJsonCodecTests` (IS-04 `nodes`/`devices`/`senders`/`receivers`, IS-05 `PATCH /staged` y respuestas `/active`/`/staged`, roundtrip `IProtocolCodec`, resolución de URLs, errores de validación).
- [x] **Red**: `NmosRouterDriverTests` (fake `HttpMessageHandler`: descubrimiento inicial, `TakeAsync` GET SDP + PATCH `/staged`, fallback `/transportfile`, fallo PATCH → `NMOS_ROUTE_FAILED`, fallo Query API → `CONNECTION_LOST` + recuperación, inventario dinámico con índices estables).
- [x] **Red**: `DriverFactoryTests.Create_Nmos_ReturnsRouterDriverOnly` (ISP estricto: `IRouterControl` sí; `ITelemetryProvider`, `IAlarmSource`, `ITallyDisplay` no).
- [x] **Green**: Implementar `NmosRouterDriver` y registrar `"Nmos"` en `DriverFactory`.
- [x] **Refactor**: 0 advertencias, `dotnet build`, `dotnet test` y auditoría de capas.

## 5. Criterios de Aceptación
- [x] `HttpRestTransport` gestiona timeouts, `CancellationToken`, cabeceras y errores HTTP sin acoplar `Broadcast.Drivers` a `Broadcast.Transports`.
- [x] `NmosJsonCodec` es puro (sin red ni E/S) y serializa/deserializa IS-04 v1.3 e IS-05 v1.1 conforme a los esquemas oficiales de AMWA.
- [x] `NmosRouterDriver` implementa únicamente `IDeviceDriver` e `IRouterControl` y está registrado dinámicamente como `"Nmos"` en `DriverFactory`.
- [x] `Broadcast.Api` y `web/` permanecen sin cambios específicos de NMOS.
- [x] `dotnet build` y `dotnet test` finalizan con código 0, 0 advertencias y 0 fallos.
- [x] `docs/DRIVERS_BACKLOG.md` refleja `nmos-is04-is05` como `done` y no existen `_ref/is-04` ni `_ref/is-05`.
