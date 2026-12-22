# Spec: Fase VH-3 — Representación Avanzada de Videohub en `Signal Flow Topology`

- **Slug**: `vh-phase3-signal-flow-videohub-topology`
- **Estado**: `done`
- **Fecha**: `2026-12-22`
- **Roadmap**: [videohub-roadmap.md](videohub-roadmap.md)
- **Depende de**: [vh-phase1-protocol-config-and-simulator.md](vh-phase1-protocol-config-and-simulator.md), [vh-phase2-catalog-presets-and-setup-ui.md](vh-phase2-catalog-presets-and-setup-ui.md)

## 1. Objetivo y No-Objetivos
- **Objetivo**: Que cualquier matriz **Blackmagic Videohub** (desde Mini `4×2` hasta `120×120 12G` y `Universal 72`) se represente en **`Signal Flow Topology`** con fidelidad de diagrama broadcast: puertos agrupados por tipo de señal/medio, selector de bancos/conectados para matrices grandes (evitando nodos gigantes ilegibles), estado físico `BNC`/`OPT`/`NONE` y propiedad de candado (`O` vs `L`) en vivo, auto-tipado de cables según el puerto origen y acceso directo a **`VideohubSetupPanel`**.
- **No-objetivos**: No cambia `Broadcast.Transports`, `Broadcast.Protocols` ni `Broadcast.Drivers`.

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | Ninguno. | N/A |
| `Broadcast.Contracts` | Ninguno. | N/A |
| `Broadcast.Transports` | Ninguno. | N/A |
| `Broadcast.Protocols` | Ninguno. | N/A |
| `Broadcast.Drivers` | Ninguno. | N/A |
| `Broadcast.Infrastructure` | Ninguno. | N/A |
| `Broadcast.Api` | Ampliar `TopologyLiveStateDto` (campo opcional retrocompatible `RouterConfigsByDevice`) en `ApiDtos.cs` y `MonitoringEndpoints.cs` para entregar `BNC`/`Optical`/`None`, `SerialPortDirections`, `TakeMode` y `LockOwnership` en un solo snapshot. | Sí (cero sockets / `ITransport`) |
| `web/` | Actualizar `types/broadcast.ts`, `App.tsx` (sync SignalR `RouterConfigurationChanged` → estado de topología), `TopologyView.tsx` (agrupación de puertos por categoría, selector `All | Connected | Bancos` en matrices grandes ≥ 24 puertos, candados `O`/`L`, badges `BNC`/`OPT`/`CTRL`/`SLV`/`AUTO`, auto-tipado de aristas al cablear), `TopologyInspector.tsx` (botón `Open Internal Setup` y detalle de hardware del puerto), `utils/topologyLayout.ts` y `styles.css`. | Sí |

## 3. Contratos, DTOs o Esquema Declarativo
- **`TopologyLiveStateDto` (`Broadcast.Api/Models/ApiDtos.cs`)**:
  - Añadir parámetro opcional `IReadOnlyDictionary<string, RouterConfigurationSnapshot>? RouterConfigsByDevice = null`.
- **Agrupación visual de puertos dentro del nodo Videohub (`TopologyView.tsx`)**:
  1. **Video SDI** (`12G-SDI` / `6G-SDI` / `3G-SDI`, badge `BNC` o `OPT` según `PortHardwareStatus`).
  2. **Monitoring OUT** (nivel `Monitoring`).
  3. **RS-422 Serial** (nivel `Serial`, con pill `CTRL` / `SLV` / `AUTO`).
  4. **Sync / Aux / Power** (`Genlock Ref IN/OUT`, `AC PSU A/B`, `USB-C Webcam`, `Ethernet TCP 9990`).
- **Escalabilidad para matrices grandes (`40×40`, `80×80`, `120×120`)**:
  - Cuando un nodo tiene ≥ 24 puertos totales, mostrar una barra compacta dentro del nodo: `All` | `Connected` | `1–20` | `21–40` | …
  - Los puertos que ya tienen algún cable conectado en la topología **siempre permanecen visibles** aunque se cambie de filtro/banco, evitando aristas huérfanas, y se invoca `useUpdateNodeInternals` tras cada cambio de banco.
- **Auto-tipado de enlaces (`onConnect`)**:
  - `Sdi3G`/`Sdi6G`/`Sdi12G`/`OpticalSdi` → `signalType: 'Sdi'` (o `'St2110'` si el destino es IP)
  - `Rs232`/`Rs422`/`EthernetControl` → `signalType: 'Control'`
  - `Genlock`/`Ptp` → `signalType: 'Reference'`
  - `AcPower` → `signalType: 'Power'`
  - `TslUmd` → `signalType: 'Tally'`
  - `AesAudio`/`Madi`/`Dante` → `signalType: 'Audio'`
- **Confirmación de reglas**: sin `IDevice` monolítica, sin OIDs SNMP literales en `.cs`, sin sockets ni `ITransport` en `Broadcast.Api`, manteniendo `NODE_TYPES` fuera del componente y `forceColorMode="dark"`.

## 4. Plan TDD (Red → Green → Refactor)
- [x] **Red**: ampliar `tests/Broadcast.Tests/TopologyTests.cs` verificando que `GET /api/topology/live-state` devuelve `RouterConfigsByDevice` con `ModelName`, `TakeMode`, `SerialPortDirections` y `VideoInputStatuses` cuando hay un `VideohubDriver` activo (y no falla si hay drivers sin `IRouterConfigurationControl`).
- [x] **Green**: implementar ampliación en `Broadcast.Api` y mejoras visuales/interactivas en `web/`.
- [x] **Refactor**: 0 warnings; ejecutar `dotnet build`, `dotnet test` y `npm run build --prefix web`.

## 5. Criterios de Aceptación
- [x] Un Videohub `40×40` o `120×120` es legible y operable en `Signal Flow` gracias al selector `All | Connected | Bancos` sin desconectar cables existentes.
- [x] Cada puerto muestra su tipo de señal/medio, estado físico (`BNC`/`OPT`/`NONE`), dirección RS-422 (`CTRL`/`SLV`/`AUTO`) y propietario de bloqueo (`O` azul/verde vs `L` rojo).
- [x] Al cablear desde cualquier puerto, el enlace hereda automáticamente el `SignalType` correcto y ejecuta la validación de compatibilidad.
- [x] El inspector permite saltar con un clic a **`Videohub Internal Setup`**.
- [x] `dotnet build`, `dotnet test` y `npm run build --prefix web` terminan con código 0.
