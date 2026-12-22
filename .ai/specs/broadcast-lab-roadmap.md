# Roadmap — Broadcast Studio Lab (Simulación de Cadena de TV / Productora)

- **Slug**: `broadcast-lab-roadmap`
- **Estado**: `done`
- **Fecha**: `2026-12-22`

## 1. Visión y Arquitectura Híbrida

Este roadmap divide en **4 fases independientes** la evolución de **BroadcastMonitor** hacia un laboratorio completo para simular, configurar, supervisar y operar una **cadena de televisión broadcast o pequeña productora de TV** desde una sola interfaz web.

### Estrategia híbrida recomendada para equipos virtuales
1. **Motores de protocolo en proceso aparte (`tools/Broadcast.Simulators`)**: hablan TCP/IP, UDP, HTTP/REST+WS (y futuros Serie/SNMP) reales en sockets reales. `Broadcast.Api` y sus transportes los tratan exactamente igual que a un equipo físico en rack.
2. **Superficies de hardware virtual integradas en la UI (`web/`)**: botonera física XY/Salvos, muro Multiviewer/UMD con Tallies en vivo, mezclador virtual PGM/PVW/CUT y consola de inyección de fallos, todo dentro del navegador.

---

## 2. Índice de Fases (planes independientes)

| Orden | Plan / Spec | Objetivo principal | Dependencias |
| :---: | :--- | :--- | :--- |
| **1** | [lab-phase1-device-catalog-port-protocols.md](lab-phase1-device-catalog-port-protocols.md) | Catálogo declarativo `/catalog/*.json` de equipos, protocolos por puerto IN/OUT, descripciones operativas y validación de compatibilidad al cablear en `Signal Flow`. | **`done`** (2026-12-22) |
| **2** | [lab-phase2-virtual-hardware-surfaces.md](lab-phase2-virtual-hardware-surfaces.md) | Superficies virtuales en UI (pestaña `Virtual Studio`): Panel de Botones XY/Lock/Salvos, Muro Multiviewer UMD con Tally en vivo y Mezclador Virtual (`ISwitcherControl`). | **`done`** (2026-12-22) |
| **3** | [lab-phase3-signal-essence-and-probe.md](lab-phase3-signal-essence-and-probe.md) | Propagación de señal viva (*Signal Essence*: formato, presencia, audio, sync, tally) y **Sonda de Señal** (*Signal Probe*) en cada puerto y enlace de la cadena. | **`done`** (2026-12-22) |
| **4** | [lab-phase4-studio-lab-orchestrator.md](lab-phase4-studio-lab-orchestrator.md) | Escenarios completos en 1 clic (`productora-tv-basica` y `cadena-broadcast-sdi-ip`), API local de control en `Broadcast.Simulators` y consola de fallos en vivo en la UI. | **`done`** (2026-12-22) |

---

## 3. Cómo invocar cada fase por separado

Puedes iniciar una sesión nueva y pegar cualquiera de estos mensajes:

- **Fase 1**:
  > `Implementa el plan .ai/specs/lab-phase1-device-catalog-port-protocols.md siguiendo SDD + TDD y las reglas de AGENTS.md.`
- **Fase 2**:
  > `Implementa el plan .ai/specs/lab-phase2-virtual-hardware-surfaces.md siguiendo SDD + TDD y las reglas de AGENTS.md.`
- **Fase 3**:
  > `Implementa el plan .ai/specs/lab-phase3-signal-essence-and-probe.md siguiendo SDD + TDD y las reglas de AGENTS.md.`
- **Fase 4**:
  > `Implementa el plan .ai/specs/lab-phase4-studio-lab-orchestrator.md siguiendo SDD + TDD y las reglas de AGENTS.md.`

---

## 4. Invariantes Obligatorias (`AGENTS.md`)

Todas las fases deben respetar sin excepción:
- **7 capas estrictas de Clean Architecture**: `Core` (sin dependencias), `Contracts` (solo `Core`), `Transports` (solo bytes/conexión), `Protocols` (codecs puros sin sockets), `Drivers` (ISP), `Infrastructure` (`Channels`, `PollingScheduler`, SQLite EF Core), `Api` (sin sockets ni `ITransport` directos).
- **ISP estricto**: prohibida cualquier interfaz monolítica `IDevice`. Cada capacidad nueva vive en su propia interfaz (`IDeviceCatalogProvider`, `ISwitcherControl`, `ISignalSourceProvider`, `IStudioLabService`).
- **Declarativo sobre hardcodeo**: prohibidos OIDs SNMP literales en `.cs` y plantillas de equipos hardcodeadas en C#; todo reside en `/profiles/*.json`, `/catalog/*.json` y `/simulators/*.json`.
- **Sin protocolos propietarios inventados**: usar exclusivamente protocolos estándar/abiertos ya documentados (`Videohub`, `SW-P-08`, `TSL UMD v3.1/v5.0`, `NMOS IS-04/05`, `SNMP`) o drivers virtuales explícitamente marcados bajo `Simulation/`.
- **Cierre de fase obligatorio**: `dotnet build`, `dotnet test` (0 errores, 0 fallidas, 0 omitidas) y `npm run build --prefix web` (exit 0) + actualización de `.ai/CURRENT_STATE.md`, `.ai/MEMORY.md` y `.ai/sessions/`.
