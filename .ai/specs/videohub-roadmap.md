# Roadmap — Blackmagic Videohub Full Series & Internal Setup

- **Slug**: `videohub-roadmap`
- **Estado**: `done`
- **Fecha**: `2026-12-22`

## 1. Visión y Alcance

Este roadmap divide en **3 fases independientes** la evolución del soporte **Blackmagic Design Videohub** en **BroadcastMonitor** para cubrir toda la gama oficial (`Mini 12G 4×2/6×2/8×4`, `10×10 / 20×20 / 40×40 / 80×80 / 120×120 12G`, `Smart Videohub CleanSwitch 12×12` y `Universal Videohub 72/288`), permitiendo inspeccionar y modificar la configuración interna **tanto en hardware real como en el simulador TCP**.

### Transporte oficial
- El **Blackmagic Videohub Ethernet Protocol v2.8** (usado por `bitfocus/companion-module-bmd-videohub`) opera exclusivamente sobre **TCP puerto `9990`** mediante bloques de texto terminados en `\n\n` y confirmaciones `ACK`/`NAK` en ventana FIFO (no usa UDP).

---

## 2. Índice de Fases (planes independientes)

| Orden | Plan / Spec | Objetivo principal | Estado |
| :---: | :--- | :--- | :---: |
| **VH-1** | [vh-phase1-protocol-config-and-simulator.md](vh-phase1-protocol-config-and-simulator.md) | Completar protocolo v2.8 (`PROTOCOL PREAMBLE`, `END PRELUDE`, `CONFIGURATION`, `SERIAL PORT DIRECTIONS`, renombrado de etiquetas, `LockOwnership` `U`/`O`/`L`/`F`), capacidad segregada `IRouterConfigurationControl`, API REST + SignalR y `VideohubTcpSimulator` fiel. | `done` |
| **VH-2** | [vh-phase2-catalog-presets-and-setup-ui.md](vh-phase2-catalog-presets-and-setup-ui.md) | Catálogo oficial completo de la serie Videohub (`catalog/`), presets de simulador (`SimulatorPresetCatalog`), ampliación de `PortMediaType` (`Sdi6G`, `OpticalSdi`, `UsbVideo`) y panel UI **`VideohubSetupPanel`** (chasis, etiquetas en vivo/CSV, `Take Mode`, `Force Unlock`, niveles `Video`/`Monitoring`/`Serial`). | `done` |
| **VH-3** | [vh-phase3-signal-flow-videohub-topology.md](vh-phase3-signal-flow-videohub-topology.md) | Representación avanzada en **`Signal Flow Topology`**: puertos agrupados por medio (`12G-SDI`/`6G-SDI`/`3G-SDI`/`Optical`/`Monitoring`/`RS-422`/`Genlock`/`AC PSU A-B`/`USB-C`), bancos/filtro `Connected` para matrices 40×40–120×120, candados `O` vs `L` y auto-tipado de enlaces. | `done` |

---

## 3. Cómo invocar cada fase por separado

Puedes iniciar una sesión nueva y pegar cualquiera de estos prompts:

- **Fase VH-1**:
  > `Implementa el plan .ai/specs/vh-phase1-protocol-config-and-simulator.md siguiendo SDD + TDD y las reglas de AGENTS.md.`
- **Fase VH-2**:
  > `Implementa el plan .ai/specs/vh-phase2-catalog-presets-and-setup-ui.md siguiendo SDD + TDD y las reglas de AGENTS.md.`
- **Fase VH-3**:
  > `Implementa el plan .ai/specs/vh-phase3-signal-flow-videohub-topology.md siguiendo SDD + TDD y las reglas de AGENTS.md.`

---

## 4. Invariantes Obligatorias (`AGENTS.md`)

- **7 capas estrictas de Clean Architecture**: `Core` (sin dependencias), `Contracts` (solo `Core`), `Transports` (solo bytes/TCP), `Protocols` (codecs puros sin sockets), `Drivers` (ISP), `Infrastructure`, `Api` (sin sockets ni `ITransport` directos).
- **ISP estricto**: prohibida una interfaz `IDevice` monolítica; la configuración interna vive en `IRouterConfigurationControl`.
- **Sin protocolos propietarios inventados**: solo bloques oficiales del **Blackmagic Videohub Ethernet Protocol v2.8**.
- **Cierre obligatorio de cada fase**: `dotnet build`, `dotnet test` (0 errores, 0 advertencias, 0 omitidas) y `npm run build --prefix web` (exit 0), más actualización de `.ai/CURRENT_STATE.md`, `.ai/MEMORY.md` y `.ai/sessions/`.
