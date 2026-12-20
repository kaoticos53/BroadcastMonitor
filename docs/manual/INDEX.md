# Índice del Manual de Uso — BroadcastMonitor

> **Base verificada del manual**: auditoría directa del repositorio actual (`master` en `495a187`), compuesto por 7 proyectos .NET 10 (`src/Broadcast.*`), frontend React 19 + TypeScript + Vite (`web/`), 5 perfiles SNMP JSON (`profiles/`), laboratorio de simuladores (`tools/Broadcast.Simulators` + `simulators/`), despliegue Docker (`Dockerfile`, `docker-compose.yml`), CI (`.github/workflows/ci.yml`) y **130/130 tests xUnit en verde**.
>
> Todo endpoint, nombre de campo, componente, puerto, clave de configuración y comportamiento documentado en este manual corresponde exclusivamente a código real del repositorio.

---

## Checklist de Progreso

| Estado | Capítulo | Contenido Principal | Diagramas Mermaid Planificados |
| :---: | :--- | :--- | :--- |
| [x] | [01-introduccion.md](01-introduccion.md) | Visión general, Clean Architecture (7 proyectos), capacidades ISP y dominio canónico | `flowchart LR` (arquitectura y flujo de datos) |
| [x] | [02-instalacion.md](02-instalacion.md) | Requisitos, ejecución local (`run.ps1` / manual), Docker Compose y variables de entorno | `flowchart TD` (topología de despliegue local vs. Docker) |
| [x] | [03-interfaz-web.md](03-interfaz-web.md) | Recorrido por `StatusBar`, vistas, `DeviceList`, paneles por capacidad, `LoginModal` y `AuditLogPanel` | `flowchart TD` (estructura de vistas y paneles condicionales) |
| [x] | [04-configuracion-equipos.md](04-configuracion-equipos.md) | Modal `Manage Devices`, *hot-reload* (`DeviceManagerService`) y los 7 `DriverType` con `SettingsJson` | `sequenceDiagram` (alta/edición en caliente y autoarranque) |
| [x] | [05-matriz-xy.md](05-matriz-xy.md) | `RouterMatrixPanel` (XY/Tabla), *Take*, *Lock/Unlock*, `SalvoPanel` y `TallyDisplayPanel` (TSL UMD) | `sequenceDiagram` (flujo `Take` end-to-end y variante NMOS) |
| [x] | [06-sinopticos.md](06-sinopticos.md) | Editor `Signal Flow Topology` (`@xyflow/react`), persistencia SQLite y semáforo de salud | `flowchart LR` (ejemplo de sinóptico de estudio) |
| [x] | [07-alarmas-historicos.md](07-alarmas-historicos.md) | `AlarmConsole`, alarmas automáticas, gráficas `recharts` (`15m`/`1h`/`24h`), *batching* y retención | `stateDiagram-v2` (ciclo de vida de alarmas) |
| [x] | [08-perfiles-snmp.md](08-perfiles-snmp.md) | Esquema JSON declarativo, los 5 perfiles RFC/ejemplo incluidos y guía para crear perfiles nuevos | `flowchart LR` (pipeline SNMP declarativo) |
| [x] | [09-mantenimiento-y-anexos.md](09-mantenimiento-y-anexos.md) | Auth/RBAC + `AuditLogs`, simuladores CLI/Docker, referencia REST/SignalR, CI, backups y diagnóstico | `flowchart TD` (flujo Auth/RBAC + registro `AuditLogs`) |
| [x] | [../MANUAL_COMPLETO.md](../MANUAL_COMPLETO.md) | Documento compilado unificado listo para lectura o exportación a PDF | Todos los diagramas integrados |

---

## Plan Detallado por Capítulo

### 01 — Introducción y Arquitectura (`01-introduccion.md`)
- Qué es **BroadcastMonitor** y qué problemas operativos resuelve (matrices SDI/IP, tallies/UMD, servidores y hardware SNMP).
- Clean Architecture estricta en 7 proyectos: `Broadcast.Core`, `Broadcast.Contracts`, `Broadcast.Transports`, `Broadcast.Protocols`, `Broadcast.Drivers`, `Broadcast.Infrastructure` y `Broadcast.Api`.
- Entidades canónicas reales (`ConnectionState`, `Device`, `DeviceConfiguration`, `Parameter`, `Alarm`, `AlarmSeverity`, `AlarmState`, `RouterPort`, `Crosspoint`, `RoutingSalvo`, `SalvoEntry`, `UmdUpdate`, `TallyState`, `TopologyLayout`, `UserRole`, `AuditLogEntry`, `Command`).
- Capacidades segregadas (ISP) expuestas vía `InMemoryDeviceRegistry`: `TelemetryProvider`, `AlarmSource`, `RouterControl`, `RouterLockControl`, `TallyDisplay`.
- Flujo unidireccional de lectura (`Transport → Codec → Driver → IEventBus → EventBusBridgeService → SQLite/SignalR → React`) y flujo de control.
- **Diagrama**: `flowchart LR` de arquitectura en capas y flujo de eventos.

### 02 — Instalación y Despliegue (`02-instalacion.md`)
- Requisitos de software: .NET 10 SDK, Node.js 22+ / npm, PowerShell (opcional para `run.ps1`) y Docker/Docker Compose (opcional).
- Arranque rápido en Windows con `run.ps1` y parada con `run.ps1 -stop` (archivo `.broadcastmonitor.run.json` y logs en `logs/api*.log`, `logs/web*.log`).
- Arranque manual en dos terminales (`http://localhost:5000` y `http://localhost:5173`, proxy Vite `/api` y `/hubs`, flag `--Simulation:Enabled=false`).
- Despliegue contenedorizado multi-stage (`Dockerfile` + `docker-compose.yml`): solo app (`http://localhost:8080`) y laboratorio con `--profile simulators`.
- Referencia de `src/Broadcast.Api/appsettings.json` (`ConnectionStrings:BroadcastDb`, `Retention:Days`, `Retention:CleanupInterval`, `TelemetryRecorder:*`, `Auth:*`) y variables de entorno Docker (`ASPNETCORE_ENVIRONMENT`, `ASPNETCORE_URLS`, `Broadcast__ProfilesDirectory`, `SIMULATOR_BIND_ADDRESS`).
- **Diagrama**: `flowchart TD` comparando despliegue local vs. Docker Compose con volúmenes (`./data`, `./profiles`, `./simulators`).

### 03 — Interfaz Web de Operación (`03-interfaz-web.md`)
- Barra superior `StatusBar.tsx`: estado SignalR (`connected`/`connecting`/`reconnecting`/`disconnected`), contador de alarmas activas/críticas, último evento, botón `Refresh`, pill de usuario/rol y `Sign In`/`Sign Out` cuando `authEnabled` es `true`.
- Navegación principal (`Operations`, `Signal Flow`, `Audit Log`) manteniendo viva la conexión SignalR en `App.tsx`.
- Barra lateral `DeviceList.tsx`: alta rápida (`+ Quick` → `POST /api/devices`), acceso a `Manage` (configuración SQLite persistente), badges de `ConnectionState` y etiquetas de capacidades.
- Paneles dinámicos en `Operations`: `ParametersPanel`, `DeviceDetailPanel`, `RouterMatrixPanel` (si `RouterControl`), `SalvoPanel`, `TallyDisplayPanel` (si `TallyDisplay`) y `AlarmConsole`.
- Vistas modales y auxiliares: `LoginModal.tsx`, `AuditLogPanel.tsx` (filtros por acción y actor) y `DeviceConfigModal.tsx`.
- **Diagrama**: `flowchart TD` de jerarquía de vistas y renderizado condicional según capacidades y autenticación.

### 04 — Configuración de Equipos y Drivers (`04-configuracion-equipos.md`)
- Diferencia entre registro rápido en memoria/DB (`+ Quick` / `POST /api/devices`) y configuración persistente gestionada por `DeviceManagerService` (`Manage` / `/api/config/devices`).
- Ciclo de vida *hot-reload*: crear, editar, deshabilitar (`Enabled=false`) y eliminar sin reiniciar la API, más autoarranque de equipos habilitados al iniciar el servicio.
- Tabla de referencia exacta de los **7 `DriverType`** registrados en `DriverFactory`:
  1. `Videohub` (TCP `9990`, autodetección de tamaño/etiquetas/locks/estados).
  2. `Swp08` (TCP `8910`, `SettingsJson`: `matrix`, `level`, `inputCount`, `outputCount`).
  3. `Nmos` (HTTP/WS `80` default / `8010` simulador, `SettingsJson`: `scheme`, `apiVersion`/`queryApiVersion`, `connectionApiVersion`, `pollIntervalSeconds`, `timeoutSeconds`, `authorization`, `enableWebSocket`).
  4. `TslUmd` (UDP/TCP `40001`, `SettingsJson`: `version`, `transport`, `dleStx`, `brightness`, `localPort`).
  5. `SnmpGeneric` (UDP `161`, `ProfilePath` relativo validado contra *path traversal*, `SettingsJson`: `community`).
  6. `SimulatedRouter` (8×8 Video, AUX 6 bloqueada inicialmente).
  7. `SimulatedTelemetry` (`cpu_temp` 58–82 °C, alarma `TEMP_HIGH` ≥ 75 °C).
- Ejemplos reales de `SettingsJson` y guía para conectar al simulador Docker (`Host: broadcast-simulators`).
- **Diagrama**: `sequenceDiagram` del flujo de alta/edición en caliente (`UI → ConfigEndpoints → DeviceManagerService → DriverFactory → IDeviceDriver`).

### 05 — Matriz XY, Lock/Unlock, Salvos y Tally/UMD (`05-matriz-xy.md`)
- `RouterMatrixPanel.tsx`: cambio entre vista `XY Matrix` y `Table`, selector de niveles (`Video`, `Monitoring`, `Serial`, `Audio`, `Data`, `Mux` según driver), filtros de entradas/salidas y *Take* con un clic.
- Comportamiento real por protocolo al ejecutar `Take`:
  - **Videohub**: ventana FIFO (`MAX_IN_FLIGHT = 4`, timeout ACK `2 s`), rechazo `409 Conflict` si salida bloqueada.
  - **SW-P-08**: trama binaria `DLE STX`/`DLE ETX` con *byte stuffing* `0x10` y checksum C2 mod 256.
  - **NMOS IS-04/IS-05**: descarga SDP desde `manifest_href` (fallback `/transportfile`), `PATCH /staged` con `activate_immediate`, actualización en vivo vía *grains* WebSocket (fallback a polling) y comando `disconnect`.
- Control de bloqueo (`IRouterLockControl`): botones `Lock`/`Unlock` mostrados solo en `Videohub` y `SimulatedRouter` (`POST /api/devices/{id}/outputs/{index}/lock|unlock`).
- `SalvoPanel.tsx`: creación/edición de macros multi-crosspoint, botón `Add current selected routes`, ejecución con reporte parcial/total (`SalvoExecutionResult`) y persistencia en tabla `Salvos`.
- `TallyDisplayPanel.tsx`: lectura/envío de textos y tallies (`Off`, `Red`, `Green`, `Amber`) vía `GET/POST /api/devices/{id}/tallies`, botón `Load` y sincronización en vivo por evento SignalR `TallyChanged`.
- **Diagramas**: `sequenceDiagram` de un `Take` genérico (`React → API → IRouterControl → Codec/Transport → Equipo → EventBus → SignalR → React`) y secuencia específica NMOS (`GET SDP` + `PATCH /staged`).

### 06 — Sinópticos y Flujo de Señal (`06-sinopticos.md`)
- Editor interactivo `TopologyView.tsx` basado en `@xyflow/react` v13 (`forceColorMode="dark"`, `Controls`, `MiniMap`).
- Operaciones disponibles: arrastrar nodos, enlazar *handle* derecho → izquierdo, `Auto Arrange`, `Inspect Device` (o doble clic), `Remove Selected Link` / teclas `Backspace`/`Delete`, `Save Layout`.
- Persistencia en tabla `TopologyLayouts` vía `GET /api/topology` y `PUT /api/topology` (validando coordenadas finitas y campos obligatorios).
- Reglas exactas de `computeHealth` en tiempo real:
  - **Rojo (`critical`)**: `Disconnected`, `Faulted` o alarmas activas con severidad `Critical`.
  - **Ámbar (`warning`)**: `Connecting`, `Reconnecting`, alarmas `Warning` activas/reconocidas o `Critical` en estado `Acked`.
  - **Verde (`connected`)**: conectado y sin alertas pendientes.
- **Diagrama**: `flowchart LR` con un ejemplo de sinóptico de estudio (`Studio A MCR Lab`: Videohub + Sirius SW-P-08 + NMOS ST 2110 + TSL UMD + SNMP).

### 07 — Alarmas, Telemetría e Históricos (`07-alarmas-historicos.md`)
- `AlarmConsole.tsx`: filtros (`All`, `Active`, `Acked`, `Cleared`), casilla `Selected device only`, severidades (`Ok`, `Warning`, `Critical`, `Unknown`) y reconocimiento (`ACK` → `POST /api/alarms/{id}/ack`).
- Alarmas automáticas generadas por los drivers (`CONNECTION_LOST` en Videohub/SW-P-08/TSL/NMOS, `NMOS_ROUTE_FAILED`, `TEMP_HIGH` en simulador, y reglas `alarmRule` de perfiles SNMP).
- `DeviceDetailPanel.tsx`:
  - Pestaña `Telemetry Charts`: gráficas de línea con `recharts`, selectores `15m`/`1h`/`24h`, cálculo de valor actual/mín/máx y anexado en tiempo real de muestras numéricas vía SignalR.
  - Pestaña `Alarm History`: últimas 100 transiciones (`GET /api/alarms/history`).
- Almacenamiento en lote (`TelemetryRecorderService`: `BufferCapacity=4096`, `MaxBatchSize=50`, `FlushInterval=1s`, política `DropOldest`) y purga automática (`RetentionCleanupService`: `Retention:Days=30`, `CleanupInterval=1h`) cubriendo `TelemetrySamples`, `AlarmHistory` y `AuditLogs`.
- **Diagrama**: `stateDiagram-v2` del ciclo de vida de una alarma (`Active → Acked → Cleared` y `Active → Cleared`).

### 08 — Perfiles SNMP Declarativos (`08-perfiles-snmp.md`)
- Regla obligatoria de arquitectura: cero OIDs literales en C#; todo se define en JSON dentro de `profiles/`.
- Esquema validado por `SnmpProfileParser` (`metrics` con `id`, `name`, `oid`, `mode: get|walk`, `dataType`, `scale`, `offset`, `unit`, `enumMap`, `alarmRule`) y compatibilidad con formato legado `parameters`/`alarms` (`generic-mib2.json`).
- Condiciones de `alarmRule` soportadas en `SnmpProfileMapper`.
- Catálogo completo de los 5 perfiles incluidos en el repositorio con sus métricas y alarmas reales:
  - `generic-mib2.json` (RFC 1213 MIB-II).
  - `windows-lhm.json` (ejemplo LibreHardwareMonitor, PEN documentación RFC 5612 `32473`).
  - `ups-rfc1628.json` (RFC 1628 UPS-MIB).
  - `switch-ifmib.json` (RFC 2863 IF-MIB).
  - `host-resources-rfc2790.json` (RFC 2790 HOST-RESOURCES-MIB).
- Guía paso a paso para añadir un nuevo perfil JSON, recargarlo sin reconstruir la imagen Docker (`./profiles:/app/profiles:ro`) y verificarlo con `GET /api/config/profiles` y `SnmpProfileTests`.
- **Diagrama**: `flowchart LR` del pipeline SNMP (`JSON Profile → SnmpProfileParser → SnmpTransport → SnmpProfileMapper → IEventBus`).

### 09 — Seguridad, Simuladores, Mantenimiento y Anexos (`09-mantenimiento-y-anexos.md`)
- **Seguridad y RBAC (`Auth:Enabled`)**: configuración en `appsettings.json`, JWT HS256 (BCL), cabecera `X-Api-Key`, query `?access_token=` para SignalR, matriz de permisos por rol (`Viewer`/`Operator`/`Admin`), `LoginModal` y `AuditLogPanel` (`GET /api/audit`).
- **Laboratorio de simuladores (`tools/Broadcast.Simulators`)**: CLI (`--scenario`, `--profile`, `--preset`, `--protocol`, `--port`, `--inputs`, `--outputs`, `--version`, `--transport`, `--bind` / `SIMULATOR_BIND_ADDRESS`), presets (`videohub-40x40`, `swp08-32x32`, `tsl-v5-multiviewer`, `nmos-st2110`), perfiles `simulators/*.json` (incluyendo `studio-a.json` y `bmd-videohub-chaos.json`), inyección de fallos y teclas interactivas (`[D]`, `[R]`, `[F]`, `[L]`, `[T]`, `[A]`, `[S]`, `[Q]`).
- **Anexo A — Referencia completa de endpoints REST** (`AuthEndpoints`, `MonitoringEndpoints`, `ConfigEndpoints`) con método, ruta, política RBAC y códigos de estado.
- **Anexo B — Eventos SignalR en `/hubs/monitoring`**: `ParameterChanged`, `AlarmRaised`, `AlarmCleared`, `AlarmAcknowledged`, `CrosspointChanged`, `RouterInventoryChanged`, `ConnectionStateChanged`, `TallyChanged`.
- **Anexo C — CI/CD, pruebas, backups SQLite y troubleshooting**: `.github/workflows/ci.yml`, `dotnet test` (130 pruebas), tablas SQLite (`DeviceConfigurations`, `devices`, `alarms`, `TelemetrySamples`, `AlarmHistory`, `TopologyLayouts`, `Salvos`, `AuditLogs`), copia de `./data/broadcast.db`, revisión de `logs/` y problemas frecuentes.
- **Diagrama**: `flowchart TD` del flujo de autenticación, autorización RBAC y escritura en `AuditLogs`.
