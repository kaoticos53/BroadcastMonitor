# Spec: TWIN-4 — UI `Simulator Bench`, Wire Log y *Front-Panels* visuales (UMD, Videohub, HyperDeck, SNMP, NMOS/Ember+)

- **Slug**: `twin-phase4-simulator-bench-ui-and-virtual-frontpanels`
- **Estado**: `draft`
- **Fecha**: `2026-12-23`
- **Roadmap**: [digital-twin-simulators-roadmap.md](digital-twin-simulators-roadmap.md) (Fase 4 de 5)
- **Dependencias**: `TWIN-2`, `TWIN-3`

## 1. Objetivo y No-Objetivos
- **Objetivo**: Dar al usuario una consola visual interactiva (**`Simulator Bench`**) dentro de `web/` —y también abrible en ventana/monitor independiente vía `?view=simulators`— para inspeccionar protocolos en vivo, inyectar errores y ver cómo reacciona cada equipo simulado como si estuviera delante del rack:
  1. **Lista de instancias simuladas activas** con badge de estado (`Listening`/`Dropped`), IP:Puerto, clientes conectados, latencia extra y estado del daemon.
  2. **`ProtocolWireLogPanel.tsx`**: consola en tiempo real (`RX` / `TX` / `FAULT`) con filtro por dirección/texto, pausa, auto-scroll, limpieza y latencia por trama.
  3. **`SimulatorFaultBar.tsx`**: barra de inyección de fallos por equipo (`Drop TCP` / `Resume`, slider de latencia `ms`, `Packet Loss %`, `Force NAK`, `Timeout No ACK`, `Clear Faults`).
  4. **Front-Panels visuales realistas** por protocolo bajo `web/src/components/simulators/`:
     - **`TslUmdFrontPanel.tsx`**: muro de visores UMD estilo rack mostrando **textos exactos**, **nivel de brillo (0–3)** y **LEDs de Tally Izquierdo / Derecho / Texto (Rojo / Verde / Ámbar)** conforme llegan paquetes reales TSL v3.1/v5.0 (tanto desde BroadcastMonitor como desde cualquier equipo externo en la LAN), más botón de *test UMD*.
     - **`VideohubFrontPanel.tsx`**: resumen del chasis interno, clientes TCP conectados, propietarios de lock (`O`/`L`), botón de **cambio local en panel frontal**, bloqueo simulado por otro controlador externo y toggle de **SDI LOS** por entrada.
     - **`HyperDeckFrontPanel.tsx`**: display OLED con estado de transporte (`PLAY`/`REC`/`STOP`/`PREVIEW`), **Timecode**, barras de capacidad de **Slot 1 / Slot 2** y botones locales (*Play/Stop/Record/Eject Slot/Disk Full*).
     - **`SnmpAgentFrontPanel.tsx`**: tabla editable de métricas del perfil MIB cargado (`set_metric`) y botones **"Fire Trap"** por cada trap definido en el perfil JSON.
     - **`NmosEmberFrontPanel.tsx`**: gestión de *senders*/*receivers* dinámicos en NMOS (`add_sender`/`remove_sender`) y controles deslizantes/editores para el árbol de parámetros `Ember+` (`set_parameter`).
  5. Acceso directo **`Open in Simulator Bench`** desde `TopologyInspector.tsx` y `DeviceConfigModal.tsx` (cuando `mode === 'Simulated'`).
- **No-objetivos**:
  - **0 cambios** en backend (`src/` y `tools/`). Consume únicamente los endpoints `/api/simulators/*` de `TWIN-2` y el estado/acciones de `TWIN-1`/`TWIN-3`.
  - No romper el *code-splitting* ni superar los `500 kB` en ningún chunk de Vite/Rollup.

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` .. `Broadcast.Api` | Ninguno. | N/A |
| `web/src/types/broadcast.ts` | Tipos `SimulatorInstanceDto`, `WireLogEntryDto`, `SimulatorFaultPayload`, tipos de estado interno por protocolo. | Sí |
| `web/src/services/api.ts` | Wrappers tipados para `/api/simulators`, `/wire-log`, `/state`, `/action`, `/faults`. | Sí |
| `web/src/components/simulators/` | `SimulatorBenchView.tsx` (lazy), `ProtocolWireLogPanel.tsx`, `SimulatorFaultBar.tsx`, `TslUmdFrontPanel.tsx`, `VideohubFrontPanel.tsx`, `HyperDeckFrontPanel.tsx`, `SnmpAgentFrontPanel.tsx`, `NmosEmberFrontPanel.tsx`. | Sí |
| `web/src/App.tsx` | Nueva pestaña `Simulator Bench` (`React.lazy`) y soporte `?view=simulators` (pop-out sin chrome innecesario para segundo monitor). | Sí |
| `web/src/components/TopologyInspector.tsx` y `DeviceConfigModal.tsx` | Enlace rápido `Open in Simulator Bench` en equipos en modo `Simulated`. | Sí |
| `web/src/__tests__/` | Suites Vitest + Testing Library para front-panels, wire log, fault bar y RBAC. | Sí |

## 3. Contratos, DTOs o Esquema Declarativo
- Polling ligero (con pausa automática cuando la pestaña no está visible y sin solapar peticiones con `AbortController`) sobre:
  - `GET /api/simulators` (lista/salud del daemon).
  - `GET /api/simulators/{deviceId}/state` (`~750 ms` o bajo demanda tras acción).
  - `GET /api/simulators/{deviceId}/wire-log?sinceSeq=<lastSeq>&limit=100` (incremental por `seq` para no retransmisiones innecesarias).
- **RBAC**:
  - `Viewer`: ve lista, *front-panels* y *Wire Log* (solo lectura; botones de fallo y acciones deshabilitados).
  - `Operator` / `Admin`: puede enviar acciones frontales, limpiar Wire Log e inyectar fallos.

## 4. Plan TDD (Red → Green → Refactor)
- [ ] **Red** (Vitest + Testing Library):
  - `TslUmdFrontPanel.test.tsx`: renderiza textos recibidos, clases CSS de tally `Red`/`Green`/`Amber` (izquierdo y derecho), nivel de brillo y dispara acción `send_test_umd` solo si `canOperate`.
  - `VideohubFrontPanel.test.tsx`: muestra clientes conectados y locks, ejecuta `front_panel_take` y `toggle_sdi_loss`, bloquea controles en modo `Viewer`.
  - `SimulatorFaultBar.test.tsx`: invoca `POST /api/simulators/{id}/faults` con `drop_connection`, `latency`, `force_nak`, `timeout_no_ack` y `clear`.
  - `ProtocolWireLogPanel.test.tsx`: filtra por `RX`/`TX`/`FAULT`, pausa nuevas inserciones al activar `Pause` y llama `clear` cuando corresponde.
  - `HyperDeckFrontPanel.test.tsx` y `SnmpAgentFrontPanel.test.tsx`: renderizado de timecode/slots y disparo de `set_metric`/`send_trap`.
- [ ] **Green**: Implementar los componentes bajo `web/src/components/simulators/`, cablear `App.tsx`, `TopologyInspector.tsx` y `DeviceConfigModal.tsx`.
- [ ] **Refactor**: Verificar `npm test --prefix web` (0 fallos), `npm run build --prefix web` (exit 0, **0 warnings de chunk > 500 kB**) y `tsc` limpio.

## 5. Criterios de Aceptación
- [ ] La pestaña `Simulator Bench` carga en diferido (`React.lazy`) y también puede abrirse en ventana independiente con `?view=simulators`.
- [ ] Al enviar un comando real TSL UMD v3.1/v5.0 (desde BroadcastMonitor o un tercero), el visor en `TslUmdFrontPanel` muestra inmediatamente el texto y los tallies exactos.
- [ ] `ProtocolWireLogPanel` muestra en vivo las tramas `RX`/`TX`/`FAULT` incrementales sin congelar la UI.
- [ ] `SimulatorFaultBar` permite provocar y revertir cortes TCP, latencia, pérdida UDP, `NAK` y timeouts desde la interfaz.
- [ ] Roles `Viewer` quedan estrictamente en modo solo lectura.
