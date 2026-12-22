# Spec: Fase 2 — Superficies Virtuales Integradas (Panel de Botones, Muro UMD y Mezclador Virtual)

- **Slug**: `lab-phase2-virtual-hardware-surfaces`
- **Estado**: `done`
- **Fecha**: `2026-12-22`
- **Roadmap**: [broadcast-lab-roadmap.md](broadcast-lab-roadmap.md)

## 1. Objetivo y No-Objetivos
- **Objetivo**: Añadir una pestaña **`Virtual Studio`** dentro de la interfaz web con tres superficies interactivas que simulan equipos físicos de control y supervisión de un control de realización/MCR:
  1. **Panel de Botones XY Virtual** (botonera física iluminada para operar cualquier matriz `IRouterControl` + `IRouterLockControl` + *Salvos* a través de sus protocolos reales).
  2. **Muro Multiviewer / Under-Monitor Displays (UMD Wall)** en cuadrícula 4×2 / 4×4 que presenta en vivo las etiquetas TSL UMD, pilotos Tally (Rojo=PGM, Verde=PVW, Ámbar=ISO) y etiquetas de fuente.
  3. **Mezclador de Realización Virtual (PGM / PVW / CUT)** respaldado por una nueva capacidad segregada `ISwitcherControl` que puede vincularse opcionalmente a un `ITallyDisplay` para disparar actualizaciones Tally/UMD reales al hacer `CUT`.
- **No-objetivos**: No implementa protocolos propietarios de mezcladores físicos (Grass Valley/ATEM/Sony) ni incluye propagación de *Signal Essence* (Fase 3) ni orquestador de escenarios (Fase 4).

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | Enums `SwitcherBus` (`Program`, `Preview`), `SwitcherTransitionType` (`Cut`, `Auto`); records `SwitcherSource`, `SwitcherState`. | Sí (cero dependencias externas) |
| `Broadcast.Contracts` | Interfaz segregada `ISwitcherControl` (`GetStateAsync`, `SelectPreviewAsync`, `SelectProgramAsync`, `CutAsync`) + evento `SwitcherStateChangedEvent` (`IDomainEvent`). | Sí (solo `Broadcast.Core`) |
| `Broadcast.Transports` | Ninguno. | N/A |
| `Broadcast.Protocols` | Ninguno. | N/A |
| `Broadcast.Drivers` | `Simulation/SimulatedSwitcherDriver` (`IDeviceDriver`, `ISwitcherControl`) con 8 fuentes configurables por `SettingsJson`. | Sí |
| `Broadcast.Infrastructure` | Registro dinámico `"SimulatedSwitcher"` en `DriverFactory` + almacenamiento del último `SwitcherState` en `InMemoryMonitoringStateStore`. | Sí |
| `Broadcast.Api` | Endpoints `/api/devices/{deviceId}/switcher*`, evento SignalR `SwitcherStateChanged` en `MonitoringHubEvents` y `EventBusBridgeService`, servicio de aplicación opcional `SwitcherTallyBridgeService` (escucha `SwitcherStateChangedEvent` y envía `UmdUpdate` a `ITallyDisplay` vinculados por config). | Sí (cero sockets / `ITransport`) |
| `web/` | Tipos/API/SignalR; nueva vista `VirtualStudioView.tsx` con `VirtualButtonPanel.tsx`, `MultiviewerWallPanel.tsx` y `VirtualSwitcherPanel.tsx`; pestaña `Virtual Studio` en `App.tsx`; estilos dark-broadcast tipo panel hardware en `styles.css`. | Sí |

## 3. Contratos, DTOs o Esquema Declarativo
- **`ISwitcherControl` (`Broadcast.Contracts`)**:
  ```csharp
  public interface ISwitcherControl
  {
      Task<SwitcherState> GetStateAsync(CancellationToken cancellationToken = default);
      Task<SwitcherState> SelectPreviewAsync(int sourceIndex, CancellationToken cancellationToken = default);
      Task<SwitcherState> SelectProgramAsync(int sourceIndex, CancellationToken cancellationToken = default);
      Task<SwitcherState> CutAsync(CancellationToken cancellationToken = default);
  }
  ```
- **Vinculación opcional Mixer → Tally (`SettingsJson` en `SimulatedSwitcher`)**:
  - `linkedTallyDeviceId`: ID del dispositivo `ITallyDisplay` (p. ej. `tsl-mv-v5` conectado al simulador UDP/TCP real).
  - `tallyScreen`: pantalla TSL (default `0`).
  - Al ejecutar `SelectPreviewAsync`, `SelectProgramAsync` o `CutAsync`, `SwitcherTallyBridgeService` envía `TallyState.Red` a la fuente en `PGM`, `TallyState.Green` a la fuente en `PVW` y `TallyState.Off` al resto.
- **Endpoints HTTP**:
  - `GET /api/devices/{deviceId}/switcher` (`Viewer`) → `SwitcherState`
  - `POST /api/devices/{deviceId}/switcher/preview` (`Operator`) → `{ sourceIndex }`
  - `POST /api/devices/{deviceId}/switcher/program` (`Operator`) → `{ sourceIndex }`
  - `POST /api/devices/{deviceId}/switcher/cut` (`Operator`) → ejecuta intercambio PGM↔PVW + `AuditLogs` (`SWITCHER_CUT`)
- **Evento SignalR**: `SwitcherStateChanged` (`SwitcherStateChangedEvent`).
- **Confirmación de reglas**: sin `IDevice` monolítica, sin OIDs SNMP literales en `.cs`, sin sockets ni `ITransport` en `Broadcast.Api`.

## 4. Plan TDD (Red → Green → Refactor)
- [x] **Red**: crear `tests/Broadcast.Tests/VirtualHardwareSurfacesTests.cs`:
  - Aserciones ISP: `SimulatedSwitcherDriver` implementa `IDeviceDriver` e `ISwitcherControl` (y NO `IRouterControl` ni `ITallyDisplay`).
  - Ciclo completo `SelectPreview` → `Cut` intercambia `PGM`/`PVW` y publica `SwitcherStateChangedEvent`.
  - Validación de índice fuera de rango (`ArgumentOutOfRangeException` → `400 BadRequest`).
  - Puente `SwitcherTallyBridgeService` dispara `SendUmdAsync` con `Red`/`Green`/`Off` en un fake `ITallyDisplay`.
  - Integración API + RBAC (`Viewer` lee, `Operator` opera, `Viewer` recibe `403` en `/cut`) + SignalR `SwitcherStateChanged`.
- [x] **Green**: implementar `Core` → `Contracts` → `Drivers` → `Infrastructure` → `Api` → `web/`.
- [x] **Refactor**: 0 warnings; ejecutar `dotnet build`, `dotnet test` y `npm run build --prefix web`.

## 5. Criterios de Aceptación
- [x] Pestaña `Virtual Studio` operativa con botonera física XY (`Take`, `Lock`, `Salvos`), muro UMD (4×2 / 4×4 con Tallies en tiempo real) y mezclador PGM/PVW/CUT.
- [x] Pulsar botones en `VirtualButtonPanel` conmuta routers reales (Videohub/SW-P-08/NMOS) a través de `Broadcast.Api` y actualiza el muro en vivo.
- [x] Pulsar `CUT` en `VirtualSwitcherPanel` actualiza el estado por SignalR y, si está vinculado a un `ITallyDisplay`, enciende Tally Rojo/Verde en el muro UMD real.
- [x] `dotnet build`, `dotnet test` y `npm run build --prefix web` terminan con código 0.
