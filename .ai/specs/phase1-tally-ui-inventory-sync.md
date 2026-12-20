# Spec: Integración UI/API de `ITallyDisplay`, `RouterInventoryChanged` y puertos por defecto

- **Slug**: `phase1-tally-ui-inventory-sync`
- **Estado**: `done`
- **Fecha**: `2026-12-20`

## 1. Objetivo y No-Objetivos
- **Objetivo**: Cerrar los tres huecos de integración entre backend y frontend:
  1. Exponer endpoints HTTP (`GET/POST /api/devices/{deviceId}/tallies`) y panel React (`TallyDisplayPanel.tsx`) operando estrictamente sobre la capacidad `ITallyDisplay`.
  2. Difundir `RouterInventoryChangedEvent` por SignalR (`MonitoringHub`) y suscribir `web/` tanto a `TallyChanged` como a `RouterInventoryChanged`.
  3. Completar `DEFAULT_PORTS` y placeholders de `SettingsJson` en `DeviceConfigModal.tsx` para `Swp08`, `TslUmd` y `Nmos`.
- **No-objetivos**:
  - Sin referencias a `TslUmdDriver`, `NmosRouterDriver` o `ITransport` en `Broadcast.Api` o `web/`.
  - Sin simulador NMOS todavía (corresponde a Fase 2).

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | Sin cambios (`TallyState`, `UmdUpdate` ya existen). | Sí |
| `Broadcast.Contracts` | Sin cambios (`ITallyDisplay`, `TallyChangedEvent`, `RouterInventoryChangedEvent` ya existen). | Sí |
| `Broadcast.Transports` | Sin cambios. | Sí |
| `Broadcast.Protocols` | Sin cambios. | Sí |
| `Broadcast.Drivers` | Sin cambios. | Sí |
| `Broadcast.Infrastructure` | Sin cambios. | Sí |
| `Broadcast.Api` | `SendUmdRequest` en `ApiDtos.cs`, `RouterInventoryChanged` en `MonitoringHub.cs`, broadcast en `EventBusBridgeService.cs`, `GET/POST /api/devices/{deviceId}/tallies` en `MonitoringEndpoints.cs`. | Sí (solo `ITallyDisplay`) |
| `web/` | Tipos en `broadcast.ts`, métodos en `apiClient.ts`, handlers en `useMonitoringHub.ts`, nuevo `TallyDisplayPanel.tsx`, integración en `App.tsx`, defaults en `DeviceConfigModal.tsx` y estilos en `styles.css`. | Sí |

## 3. Contratos, DTOs o Esquema Declarativo
- `SendUmdRequest(int Index, string Text, TallyState LeftTally = Off, TallyState RightTally = Off, TallyState TextTally = Off, int Screen = 0)`.
- `GET /api/devices/{deviceId}/tallies` → `200 OK` (`UmdUpdate[]`) | `400` sin `ITallyDisplay` | `404` inexistente.
- `POST /api/devices/{deviceId}/tallies` → `200 OK` (`UmdUpdate`) | `400` validación o sin `ITallyDisplay` | `404` inexistente | `409` conflicto/estado inválido.
- SignalR: `MonitoringHubEvents.RouterInventoryChanged` y `MonitoringHubEvents.TallyChanged`.
- Confirmar: sin `IDevice` monolítica, sin OIDs SNMP literales en `.cs`, sin sockets en `Broadcast.Api`.

## 4. Plan TDD (Red → Green → Refactor)
- [x] **Red**: `TallyAndInventoryApiTests.TallyEndpoints_GetAndSendUmd_WorksViaITallyDisplay_AndRejectsNonTallyDevice` y `MonitoringHub_BroadcastsTallyChangedAndRouterInventoryChanged`.
- [x] **Green**: `SendUmdRequest`, `RouterInventoryChanged`, `/api/devices/{deviceId}/tallies` en `Broadcast.Api`.
- [x] **Green**: `TallyDisplayPanel.tsx`, SignalR handlers en `useMonitoringHub.ts` / `App.tsx` y defaults en `DeviceConfigModal.tsx`.
- [x] **Refactor**: 0 advertencias, `dotnet build`, `dotnet test`, `npm run build` y auditoría de `Broadcast.Api`.

## 5. Criterios de Aceptación
- [x] `GET/POST /api/devices/{deviceId}/tallies` opera únicamente vía `ITallyDisplay` con códigos HTTP correctos (`200`, `400`, `404`, `409`).
- [x] SignalR difunde `TallyChanged` y `RouterInventoryChanged` y la UI actualiza tallies y puertos en tiempo real.
- [x] `DeviceConfigModal.tsx` pre-rellena puertos y hints de `SettingsJson` para `Videohub`, `Swp08`, `TslUmd`, `Nmos` y `SnmpGeneric`.
- [x] `dotnet build`, `dotnet test` y `npm run build` terminan con código 0.
