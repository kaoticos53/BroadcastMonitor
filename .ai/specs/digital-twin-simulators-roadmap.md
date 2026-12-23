# Roadmap — Protocol-Faithful Digital Twin & Simulator Bench

- **Slug**: `digital-twin-simulators-roadmap`
- **Estado**: `approved`
- **Fecha**: `2026-12-23`

## 1. Visión y Alcance

Este roadmap sustituye progresivamente los equipos virtuales *hardcoded* por un **banco de simulación fiel al protocolo (*Hardware-in-the-Loop / Digital Twin*)** en **5 fases independientes**:

1. **Mismo driver real en ambos modos**: cada equipo en **Manage Devices** utiliza siempre su driver de producción (`VideohubDriver`, `Swp08Driver`, `TslUmdDriver`, `HyperDeckDriver`, `NmosRouterDriver`, `EmberPlusDriver`, `SnmpGenericDriver`), cambiando únicamente su modo (`Real` | `Simulated`) y su endpoint.
2. **Sidecar Simulator Daemon (`tools/Broadcast.Simulators`)**: proceso independiente gestionado dinámicamente por HTTP (`--daemon --control-port 8099`), sin abrir sockets desde `Broadcast.Api`.
3. **Direccionamiento IP dual**:
   - Por defecto: **loopback dedicado `127.0.10.x` con puertos estándar reales** (`9990`, `9993`, `40001`, `8010`, `9000`, `16100`/`161`), cero configuración en Windows y sin colisiones entre múltiples instancias.
   - Opcional (equipos físicos externos en la LAN): **IPs secundarias** en la NIC de Windows mediante `scripts/lab-net.ps1` (`-Add`/`-Remove`/`-List`).
4. **Inspección de protocolo y *Front-Panels* visuales (`Simulator Bench`)**: consola **Wire Log** en vivo (`RX`/`TX`/`FAULT`), inyección de fallos reales (red y hardware), y frontales realistas por equipo (empezando por visores **TSL UMD** con textos/tallies en vivo, **Videohub**, **HyperDeck**, **SNMP Agent** y **NMOS / Ember+**).
5. **Intercambiabilidad 1:1 y retiro de *fakes* legados**: pasar de `Simulated` a `Real` (por equipo o globalmente) conserva intactos IDs, topología, cables, etiquetas de puerto, salvos, snapshots y reglas de automatización.

---

## 2. Índice de Fases (planes independientes)

| Orden | Plan / Spec | Dependencia | Objetivo principal | Estado |
| :---: | :--- | :---: | :--- | :---: |
| **TWIN-1** | [twin-phase1-daemon-lifecycle-wirelog-and-loopback.md](twin-phase1-daemon-lifecycle-wirelog-and-loopback.md) | — | Daemon dinámico `--daemon --control-port 8099`, bind IP por instancia (`127.0.10.x` / LAN), CRUD en caliente (`/control/instances`), `ProtocolWireLog` acotado, estado interno/acciones frontales, `FaultInjector` ampliado (`force_nak`, `packet_loss`, `timeout_no_ack`), arranque en `run.ps1` y `scripts/lab-net.ps1`. | `done` |
| **TWIN-2** | [twin-phase2-dual-mode-device-config-and-orchestrator.md](twin-phase2-dual-mode-device-config-and-orchestrator.md) | TWIN-1 | Modo dual `DeviceOperationMode` (`Real` \| `Simulated`) en `DeviceConfiguration`, `SimulatedEndpointAllocator`, `ISimulatorDaemonClient` + `HttpSimulatorDaemonClient` (sin sockets en API), `DriverFactory` con el driver real sobre `SimulatedEndpoint`, hot-swap en `DeviceManagerService`, API `/api/simulators/*` y UI dual en `DeviceConfigModal.tsx`. | `draft` |
| **TWIN-3** | [twin-phase3-snmp-and-emberplus-protocol-simulators.md](twin-phase3-snmp-and-emberplus-protocol-simulators.md) | TWIN-1 | Paridad 100 % de protocolos: `SnmpAgentSimulator` (SNMPv2c `GET`/`GETNEXT`/`GETBULK` + `TRAP` desde `/profiles/*.json`, 0 OIDs en `.cs`) y `EmberPlusTcpSimulator` (`S101`/`Glow`, TCP 9000) con Wire Log e integración en `SimulatorHostManager` y aprovisionamiento. | `draft` |
| **TWIN-4** | [twin-phase4-simulator-bench-ui-and-virtual-frontpanels.md](twin-phase4-simulator-bench-ui-and-virtual-frontpanels.md) | TWIN-2, TWIN-3 | Pestaña **`Simulator Bench`** (y modo pop-out `?view=simulators`) con `ProtocolWireLogPanel`, `SimulatorFaultBar` y *front-panels* visuales: `TslUmdFrontPanel`, `VideohubFrontPanel`, `HyperDeckFrontPanel`, `SnmpAgentFrontPanel` y `NmosEmberFrontPanel`. | `draft` |
| **TWIN-5** | [twin-phase5-catalog-parity-hybrid-workflows-and-legacy-cleanup.md](twin-phase5-catalog-parity-hybrid-workflows-and-legacy-cleanup.md) | TWIN-2, TWIN-3, TWIN-4 | `simulatorDefaults` declarativos en `/catalog/*.json`, selector global de planta (`All Simulated` \| `Hybrid` \| `All Real`), retirada de *fakes* legados del selector de nuevos equipos (manteniendo utilidades de diagrama) y prueba E2E de swap `Simulated` → `Real` sin pérdida de configuración. | `draft` |

---

## 3. Cómo invocar cada fase por separado

Puedes iniciar una sesión nueva (o continuar en esta) y pegar cualquiera de estos prompts:

- **Fase TWIN-1**:
  > `Implementa el plan .ai/specs/twin-phase1-daemon-lifecycle-wirelog-and-loopback.md siguiendo SDD + TDD y las reglas de AGENTS.md.`
- **Fase TWIN-2**:
  > `Implementa el plan .ai/specs/twin-phase2-dual-mode-device-config-and-orchestrator.md siguiendo SDD + TDD y las reglas de AGENTS.md.`
- **Fase TWIN-3**:
  > `Implementa el plan .ai/specs/twin-phase3-snmp-and-emberplus-protocol-simulators.md siguiendo SDD + TDD y las reglas de AGENTS.md.`
- **Fase TWIN-4**:
  > `Implementa el plan .ai/specs/twin-phase4-simulator-bench-ui-and-virtual-frontpanels.md siguiendo SDD + TDD y las reglas de AGENTS.md.`
- **Fase TWIN-5**:
  > `Implementa el plan .ai/specs/twin-phase5-catalog-parity-hybrid-workflows-and-legacy-cleanup.md siguiendo SDD + TDD y las reglas de AGENTS.md.`

---

## 4. Invariantes Obligatorias (`AGENTS.md`)

- **7 capas estrictas de Clean Architecture**: `Core` (sin dependencias), `Contracts` (solo `Core`), `Transports` (solo bytes/red), `Protocols` (codecs/mappers puros sin sockets), `Drivers` (ISP), `Infrastructure`, `Api` (sin sockets ni `ITransport` directos).
- **Cero sockets en `Broadcast.Api`**: toda comunicación con `tools/Broadcast.Simulators` pasa exclusivamente por `ISimulatorDaemonClient` / `IHttpRestTransport`.
- **Cero OIDs SNMP literales en `.cs`**: tanto el driver como `SnmpAgentSimulator` cargan OIDs exclusivamente desde `/profiles/*.json`.
- **Cero protocolos inventados**: todos los simuladores reutilizan los codecs y especificaciones ya implementados en `src/Broadcast.Protocols`.
- **Cierre obligatorio de cada fase**: `dotnet build -c Release BroadcastMonitor.sln`, `dotnet test -c Release BroadcastMonitor.sln --no-build` (0 advertencias, 0 errores, 0 omitidas), y cuando toque `web/`, `npm test --prefix web` y `npm run build --prefix web` (exit 0, 0 chunks > 500 kB), más actualización de `.ai/CURRENT_STATE.md`, `.ai/MEMORY.md` y `.ai/sessions/`.
