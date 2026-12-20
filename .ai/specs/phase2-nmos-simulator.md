# Spec: Simulador NMOS HTTP (IS-04 v1.3 + IS-05 v1.1) y perfil Docker Compose

- **Slug**: `phase2-nmos-simulator`
- **Estado**: `done`
- **Fecha**: `2026-12-20`

## 1. Objetivo y No-Objetivos
- **Objetivo**: Añadir un simulador ligero AMWA NMOS (`NmosHttpSimulator`) en `tools/Broadcast.Simulators` sobre `TcpListener` (sin `HttpListener`, compatible con puerto efímero `0` y contenedores `0.0.0.0`) que permita validar `NmosRouterDriver` de extremo a extremo: descubrimiento IS-04 v1.3, SDP `/transportfile`, `PATCH /staged`, alta dinámica de senders, inyección de fallos y caída/recuperación.
- **No-objetivos**:
  - Sin cambios en `src/` (toda la lógica vive en `tools/Broadcast.Simulators` y `simulators/`).
  - Sin suscripciones WebSocket IS-04 (corresponden a Fase 4).

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `src/*` (`Broadcast.Core`..`Api`) | Sin cambios. | Sí |
| `tools/Broadcast.Simulators` | `NmosHttpSimulator.cs`, `SimulatorProtocol.Nmos` / `NmosProfileOptions`, validación en `SimulatorProfileLoader`, preset `nmos-st2110` en `SimulatorPresetCatalog`, soporte en `SimulatorHostManager`, `Program.cs` (`--protocol nmos`, hotkey `[A]`), `Dockerfile` (`EXPOSE 8010`). | Sí (solo referencia `Broadcast.Protocols`) |
| `simulators/` | Nuevo `nmos-studio-ip.json` y entrada `nmos-ip` en `studio-a.json`. | Sí |
| `docker-compose.yml` / `README.md` | Puerto `8010:8010` en `broadcast-simulators` y documentación CLI/Docker. | Sí |
| `tests/Broadcast.Tests` | Nuevo `NmosSimulatorIntegrationTests.cs` y actualización de `SimulatorScenariosTests.cs`. | Sí |

## 3. Contratos, DTOs o Esquema Declarativo
- Endpoints HTTP/1.1 (`Connection: close`, `Content-Length` exacto):
  - `GET /x-nmos/query/{v}/nodes`
  - `GET /x-nmos/query/{v}/devices` (`urn:x-nmos:control:sr-ctrl/{connV}`)
  - `GET /x-nmos/query/{v}/senders` (`manifest_href` derivado del header `Host`)
  - `GET /x-nmos/query/{v}/receivers` (`subscription: { sender_id, active }`)
  - `GET /x-nmos/connection/{connV}/single/senders/{id}/transportfile` (`application/sdp`)
  - `GET /x-nmos/connection/{connV}/single/receivers/{id}/active` y `/staged`
  - `PATCH /x-nmos/connection/{connV}/single/receivers/{id}/staged` (`200 OK` o `500` con `FaultInjector`)
- Confirmar: sin `IDevice` monolítica, sin OIDs SNMP en `.cs`, sin sockets en `Broadcast.Api`.

## 4. Plan TDD (Red → Green → Refactor)
- [x] **Red**: `NmosSimulatorIntegrationTests` (fallo de compilación esperado antes de `NmosHttpSimulator.cs`).
- [x] **Green**: `NmosHttpSimulator.cs`, cableado en `SimulatorHostManager` y `Program.cs`, `Dockerfile`, `docker-compose.yml`, `README.md`.
- [x] **Refactor**: 0 advertencias, `dotnet build` y `dotnet test`.

## 5. Criterios de Aceptación
- [x] `NmosRouterDriver` + `HttpRestTransport` descubren, conmutan, detectan nuevos senders y gestionan caída/recuperación contra `NmosHttpSimulator`.
- [x] `simulators/nmos-studio-ip.json`, preset `nmos-st2110` y `studio-a.json` (4 dispositivos) validan y soportan inyección de fallos.
- [x] `dotnet build` y `dotnet test` terminan con código 0, 0 advertencias y 0 fallos.
