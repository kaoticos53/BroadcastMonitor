# Spec: TWIN-1 — Daemon dinámico, bind por IP loopback/LAN, Wire Log y Fault Injector ampliado

- **Slug**: `twin-phase1-daemon-lifecycle-wirelog-and-loopback`
- **Estado**: `done`
- **Fecha**: `2026-12-23`
- **Roadmap**: [digital-twin-simulators-roadmap.md](digital-twin-simulators-roadmap.md) (Fase 1 de 5)

## 1. Objetivo y No-Objetivos
- **Objetivo**: Evolucionar `tools/Broadcast.Simulators` para operar como un **daemon gestionado dinámicamente por HTTP** (`--daemon --control-port 8099`) capaz de:
  1. Crear y destruir simuladores en caliente asignando una **IP de enlace propia por instancia** (por defecto `127.0.10.x` con puertos estándar reales `9990`, `9993`, `40001`, `8010`, `9000`, o una IP secundaria de la LAN cuando se quiera recibir tráfico desde hardware físico externo).
  2. Registrar en memoria cada trama recibida/enviada/fallo en un **`ProtocolWireLog` acotado** (`200` entradas por instancia, *thread-safe*).
  3. Exponer el **estado interno real** de cada simulador (crosspoints/locks/clientes en Videohub, displays/tallies en TSL UMD, transporte/TC/slots en HyperDeck, senders/receivers en NMOS, rutas en SW-P-08) y permitir **acciones locales de panel frontal**.
  4. Ampliar `FaultInjector` con `force_nak`, `packet_loss` y `timeout_no_ack` manteniendo compatibilidad total con los endpoints existentes.
  5. Integrar el arranque/parada automática del daemon en `run.ps1` y ofrecer el helper opcional `scripts/lab-net.ps1` (`-Add`, `-Remove`, `-List`) para IPs secundarias en Windows.
- **No-objetivos**:
  - No modificar todavía ningún proyecto bajo `src/Broadcast.*` ni `web/`.
  - No añadir aún `SnmpAgentSimulator` ni `EmberPlusTcpSimulator` (se implementan en `TWIN-3`).
  - No modificar `Broadcast.Api` ni añadir tablas SQLite (se realiza en `TWIN-2`).

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | Ninguno. | N/A |
| `Broadcast.Contracts` | Ninguno. | N/A |
| `Broadcast.Transports` | Ninguno. | N/A |
| `Broadcast.Protocols` | Ninguno. | N/A |
| `Broadcast.Drivers` | Ninguno. | N/A |
| `Broadcast.Infrastructure` | Ninguno. | N/A |
| `Broadcast.Api` | Ninguno. | N/A |
| `tools/Broadcast.Simulators` | `--daemon` en `Program.cs`, `ProtocolWireLog.cs`, CRUD dinámico y bind por instancia en `SimulatorHostManager.cs`, nuevos endpoints en `SimulatorControlHttpServer.cs`, extensión de `FaultInjector.cs` e instrumentación de `VideohubTcpSimulator`, `Swp08TcpSimulator`, `TslUmdSimulator`, `HyperDeckTcpSimulator` y `NmosHttpSimulator`. | Sí (sigue referenciando solo `Broadcast.Protocols`). |
| `scripts/` y `run.ps1` | Nuevo `scripts/lab-net.ps1` (IPs secundarias IPv4 Windows opcionales); `run.ps1` arranca/detiene el daemon con `--daemon --control-port 8099`. | Sí |
| `web/` | Ninguno. | N/A |
| `tests/Broadcast.Tests` | Nuevos tests unitarios e integración contra `SimulatorControlHttpServer` y `SimulatorHostManager`. | Sí |

## 3. Contratos, DTOs o Esquema Declarativo

### 3.1 CLI y modos en `tools/Broadcast.Simulators`
- `Broadcast.Simulators --daemon --control-port 8099 [--bind 127.0.0.1]`
  - Arranca `SimulatorHostManager` vacío (sin escenarios estáticos obligatorios) y escucha solo el plano de control HTTP.
  - Sigue soportando `--scenario`, `--profile`, `--preset` y flags sueltos sin romper compatibilidad.

### 3.2 Nuevas rutas HTTP en `SimulatorControlHttpServer`
Se preservan `GET /control/status` y `POST /control/faults` (usados por `Studio Lab`). Se añaden:
- `POST /control/instances` — Crea y arranca una instancia:
  ```json
  {
    "id": "rtr-mcr-1",
    "protocol": "Videohub",
    "bindAddress": "127.0.10.1",
    "port": 9990,
    "options": { "videoInputs": 40, "videoOutputs": 40, "modelName": "Smart Videohub 40x40 12G" }
  }
  ```
  - Responde `201 Created` (o `200 OK` idempotente si ya existe con la misma configuración, o `409 Conflict` si el endpoint está ocupado).
- `DELETE /control/instances/{id}` — Detiene, libera el socket y elimina la instancia (`204 No Content` / `404 Not Found`).
- `GET /control/instances/{id}/wire-log?sinceSeq=0&limit=100` — Devuelve entradas de `ProtocolWireLog`:
  ```json
  {
    "instanceId": "rtr-mcr-1",
    "latestSeq": 42,
    "entries": [
      { "seq": 42, "timestamp": "...", "direction": "RX", "remote": "127.0.0.1:54321", "summary": "VIDEO OUTPUT ROUTING: 0 3", "rawPreview": "...", "latencyMs": 1.4 }
    ]
  }
  ```
- `DELETE /control/instances/{id}/wire-log` — Limpia el buffer circular de la instancia.
- `GET /control/instances/{id}/state` — Snapshot estructurado del estado interno específico del protocolo (`crosspoints`, `locks`, `clients`, `displays`, `transport`, `slots`, `senders`, `receivers`, `faults`).
- `POST /control/instances/{id}/action` — Ejecuta una acción local de panel frontal (ej. Videohub `front_panel_take`, `external_lock`, `toggle_sdi_loss`; HyperDeck `play`/`stop`/`record`/`toggle_slot_media`/`set_disk_full`; TSL `send_test_umd`; NMOS `add_sender`/`remove_sender`).

### 3.3 Extensiones en `FaultInjector`
- Nuevas propiedades *thread-safe*:
  - `ForceNak` (`bool`): responde `NAK` / error de sintaxis de protocolo antes de aplicar la orden.
  - `TimeoutNoAck` (`bool`): recibe la trama pero omite el envío de ACK/respuesta para probar timeouts y reintentos del driver real.
  - `PacketLossPercent` (`int`, `0..100`): descarta paquetes UDP/respuestas con probabilidad controlada (determinista con seed opcional en tests).
- Compatibles con `POST /control/faults` (`faultType`: `"force_nak"`, `"timeout_no_ack"`, `"packet_loss"`, además de los existentes `"drop_connection"`, `"resume"`, `"latency"`, `"clear"`, `"signal_loss"`).

### 3.4 Helper de red opcional `scripts/lab-net.ps1`
- Parámetros: `-InterfaceAlias`, `-Addresses` (array CIDR/IPv4), `-Mask` (default `255.255.255.0`), `-Add`, `-Remove`, `-List`.
- Comprueba privilegios de Administrador antes de llamar a `netsh interface ipv4 add/delete address` y avisa si falta regla de Firewall para los puertos del lab.

### 3.5 `run.ps1`
- Añade `simPid` al `.broadcastmonitor.run.json`, arranca `Broadcast.Simulators --daemon --control-port 8099`, espera `/control/status`, y detiene el daemon en `.\run.ps1 -Stop`.

## 4. Plan TDD (Red → Green → Refactor)
- [x] **Red**: En `tests/Broadcast.Tests/SimulatorDaemonTests.cs`:
  - `Daemon_CreatesTwoVideohubs_OnDistinctLoopbackIps_WithStandardPort`: crea dos instancias Videohub en `127.0.10.10:0` y `127.0.10.11:0` (o puerto fijo efímero común en `127.0.10.x`), verifica que ambas escuchan en paralelo, las detiene con `DELETE` y confirma `404` posterior.
  - `WireLog_CapturesRxTxAndFaultEntries_WithBoundedCapacity`: verifica que un buffer de capacidad 5 descarta las más antiguas manteniendo `seq` monotónico y que los comandos TCP reales generan entradas `RX` y `TX`.
  - `FaultInjector_ForceNakAndTimeoutNoAck_AffectRealProtocolTraffic`: verifica que un Videohub con `force_nak` devuelve `NAK\n\n` y con `timeout_no_ack` no responde dentro del timeout.
  - `InstanceStateAndAction_VideohubAndTslUmd_ExposeInternalState`: verifica que una acción `front_panel_take` actualiza `GET /state` y que un paquete TSL UMD v5 real actualiza `displays` en `GET /state`.
  - `LegacyEndpoints_StatusAndFaults_RemainBackwardsCompatible`: verifica que `GET /control/status` y `POST /control/faults` siguen funcionando igual que en `Studio Lab`.
- [x] **Green**: Implementar `ProtocolWireLog`, ampliar `FaultInjector`, instrumentar simuladores existentes, añadir CRUD/state/action/wire-log en `SimulatorHostManager` y `SimulatorControlHttpServer`, añadir `--daemon` en `Program.cs`, actualizar `run.ps1` y crear `scripts/lab-net.ps1`.
- [x] **Refactor**: Eliminar duplicación en lectura/escritura JSON del servidor HTTP, asegurar **0 warnings**, sin `async void` ni bloqueos síncronos. Verificar `dotnet build -c Release BroadcastMonitor.sln` y `dotnet test -c Release BroadcastMonitor.sln --no-build`.

## 5. Criterios de Aceptación
- [x] `Broadcast.Simulators --daemon --control-port 8099` arranca vacío y permite crear/eliminar múltiples instancias del mismo protocolo con el mismo puerto estándar en IPs `127.0.10.x` distintas.
- [x] `GET /control/instances/{id}/wire-log` muestra las tramas `RX`/`TX`/`FAULT` reales con `seq` incremental y límite acotado.
- [x] `GET /control/instances/{id}/state` y `POST /control/instances/{id}/action` reflejan y mutan el estado interno real de Videohub, TSL UMD, HyperDeck, SW-P-08 y NMOS.
- [x] `force_nak`, `timeout_no_ack` y `packet_loss` funcionan sin tirar excepciones no controladas.
- [x] `run.ps1` gestiona `simPid` limpiamente en arranque y parada (`-Stop`).
- [x] `scripts/lab-net.ps1` soporta `-List`, `-Add` y `-Remove` para IPs secundarias LAN.
- [x] 0 cambios en `src/Broadcast.*` y 0 advertencias de compilación.
