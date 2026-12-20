# MEMORY.md — Memoria Estable de BroadcastMonitor

> Mantener ≤ 150 líneas. Solo hechos duraderos, mapa por capas, ADRs y pitfalls verificados.

## Mapa del Repositorio

- **`src/Broadcast.Core`**: enums y records inmutables sin dependencias (`ConnectionState`, `AlarmSeverity`, `AlarmState`, `RouterPortDirection`, `TallyState`, `UmdUpdate`, `Device`, `DeviceConfiguration`, `Parameter`, `Alarm`, `TelemetrySample`, `AlarmHistoryEntry`, `Topology*`, `RouterPort`, `Crosspoint`, `Command`, `CommandResult`).
- **`src/Broadcast.Contracts`**:
  - Capacidades/ISP: `ITransport`, `ISnmpTransport`, `IHttpRestTransport`, `HttpRestResponse`, `SnmpVariable`, `IProtocolCodec<TMessage>`, `IDeviceDriver`, `ITelemetryProvider`, `IAlarmSource`, `IRouterControl`, `ITallyDisplay`, `IEventBus`, `IPollingScheduler`, `IDeviceRegistry`, `IMonitoringStateStore`, `IDriverFactory`, `IDeviceManager`.
  - Eventos (`Events/`): `IDomainEvent`, `ParameterChangedEvent`, `AlarmRaisedEvent`, `AlarmAcknowledgedEvent`, `AlarmClearedEvent`, `CrosspointChangedEvent`, `RouterInventoryChangedEvent`, `ConnectionStateChangedEvent`, `TallyChangedEvent`.
  - Persistencia (`Persistence/`): `IDeviceRepository`, `IAlarmRepository`, `IDeviceConfigurationRepository`, `ITelemetryHistoryRepository`, `IAlarmHistoryRepository`, `ITopologyRepository`.
- **`src/Broadcast.Transports`**: `ExponentialBackoffPolicy`, `TransportOptions`, `TransportBase`, `TcpTransport`, `UdpTransport` (sin `Connect`, escucha abierta en `LocalPort` + `BoundLocalPort`), `SerialTransport` (`System.IO.Ports`), `SnmpTransport` (`Lextm.SharpSnmpLib`), `HttpRestTransport` (`HttpClient`, timeouts explícitos, `HttpMessageHandler` inyectable). **Único proyecto** con `Lextm.SharpSnmpLib` y `System.IO.Ports`.
- **`src/Broadcast.Protocols`**:
  - `Videohub/`: `VideohubModels`, `VideohubCodec` (puro, framing `\n\n` / `\r\n\r\n`, puerto 9990).
  - `Swp08/`: `Swp08Models`, `Swp08Codec` (puro, binario `DLE STX`/`DLE ETX`, byte stuffing `0x10`, `BYTE_COUNT`, checksum C2 mod 256, buffer interno `Feed`).
  - `TslUmd/`: `TslUmdModels`, `TslUmdCodec` (puro, v3.1 18B ASCII y v5.0 LE ASCII/UTF-16LE + `DLE/STX` `0xFE 0x02`, buffer interno `Feed`, puerto 40001).
  - `Nmos/`: `NmosModels` (IS-04 v1.3 / IS-05 v1.1), `NmosJsonCodec` (`IProtocolCodec<NmosReceiverStageRequest>`, puro, resolución `sr-ctrl` y fallback `/transportfile`).
  - `Snmp/`: `SnmpProfileModels`, `SnmpProfileParser` (`IProtocolCodec<SnmpProfile>`), `SnmpProfileMapper` (`get`/`walk`, `scale`, `offset`, `enumMap`, `alarmRule`).
- **`src/Broadcast.Drivers`**:
  - `Videohub/VideohubDriver`: `IDeviceDriver`, `IRouterControl` (`TakeAsync` → `RouteAsync`). Ventana FIFO `MAX_IN_FLIGHT = 4`, `ACK_TIMEOUT = 2s`, reconexión y `CONNECTION_LOST`.
  - `Swp08/Swp08Driver`: `IDeviceDriver`, `IRouterControl` (reutiliza `TcpTransport`, `Swp08Codec.Feed`, reconexión/`CONNECTION_LOST`).
  - `Nmos/NmosRouterDriver`: `IDeviceDriver`, `IRouterControl` (reutiliza `IHttpRestTransport`, `NmosJsonCodec`, `IPollingScheduler`, `CONNECTION_LOST`, `NMOS_ROUTE_FAILED`).
  - `TslUmd/TslUmdDriver`: `IDeviceDriver`, `ITallyDisplay` (reutiliza `UdpTransport`/`TcpTransport`, `TslUmdCodec.Feed`, `TallyChangedEvent`, `CONNECTION_LOST`).
  - `Snmp/SnmpDeviceDriver` y `Snmp/SnmpGenericDriver`: `IDeviceDriver`, `ITelemetryProvider`, `IAlarmSource`. Cargan perfiles JSON sin OIDs en C#.
  - `Simulation/SimulatedRouterDriver` (8×8, AUX 6 bloqueada) y `Simulation/SimulatedTelemetryDriver` (`cpu_temp` 58–82 °C, alarma `TEMP_HIGH` ≥ 75 °C).
- **`src/Broadcast.Infrastructure`**:
  - `Messaging/InMemoryEventBus` (`System.Threading.Channels`, canales bounded por suscriptor).
  - `Scheduling/PollingScheduler` (`PeriodicTimer`, implementa `IPollingScheduler`).
  - `Profiles/SnmpProfileLoader`.
  - `Runtime/InMemoryDeviceRegistry`, `InMemoryMonitoringStateStore`, `DriverFactory` (`DriverFactoryOptions`, `DriverRegistration`).
  - `History/`: `TelemetryRecorderOptions`, `TelemetryRecorderService` (`BackgroundService`, batching no bloqueante vía `Channel` `DropOldest`), `RetentionOptions`, `RetentionCleanupResult`, `RetentionCleanupService` (`PeriodicTimer`, default 30 días).
  - `Persistence/AppDbContext` (base de `BroadcastDbContext`), `DeviceConfigurationEntity`, `DeviceEntity`, `AlarmEntity`, `TelemetrySampleEntity`, `AlarmHistoryEntity`, `TopologyLayoutEntity`, `SqliteDeviceConfigurationRepository`, `SqliteDeviceRepository`, `SqliteAlarmRepository`, `SqliteTelemetryHistoryRepository`, `SqliteAlarmHistoryRepository`, `SqliteTopologyRepository` (EF Core SQLite `10.0.*`).
- **`src/Broadcast.Api`**: `Program.cs` (DI, CORS `FrontendDev` `localhost:5173`, `JsonStringEnumConverter`, copia `profiles/*.json`, `CREATE TABLE IF NOT EXISTS` para `DeviceConfigurations`/`TelemetrySamples`/`AlarmHistory`/`TopologyLayouts`, creación automática de directorio padre SQLite, `UseDefaultFiles`/`UseStaticFiles`/`MapFallbackToFile("index.html")` en producción con `404` explícito en `/api/{**slug}`), `appsettings.json`, `Hubs/MonitoringHub` (`/hubs/monitoring`), `Services/EventBusBridgeService`, `Services/DeviceManagerService`, `Services/DevelopmentSimulationHostedService`, `Endpoints/MonitoringEndpoints`, `Endpoints/ConfigEndpoints`, `Models/ApiDtos`. Sin sockets ni `ITransport`.
- **`profiles/`**: `generic-mib2.json` (RFC 1213), `windows-lhm.json` (ejemplo PEN documentación RFC 5612 `32473`).
- **`web/`**: React 19 + TypeScript + Vite + `@microsoft/signalr` + `recharts` + `@xyflow/react` v13 (`components/DeviceDetailPanel.tsx`, `components/RouterMatrixPanel.tsx` XY + Table + filtros, `components/TopologyView.tsx` sinóptico en tiempo real). Proxy `/api` y `/hubs` → `localhost:5000`.
- **`tools/Broadcast.Simulators`**: CLI multi-protocolo (`--profile`, `--preset`, `--scenario`, `--bind`, `--protocol`, `--port`, `--inputs`, `--outputs`, `--version`, `--transport`), `SIMULATOR_BIND_ADDRESS` (default `127.0.0.1`, `0.0.0.0` en Docker), `SimulatorProfileLoader`, `SimulatorPresetCatalog`, `SimulatorScenarioLoader`, `SimulatorHostManager`, `FaultInjector`, `VideohubTcpSimulator`, `Swp08TcpSimulator`, `TslUmdSimulator` y `Dockerfile` (`dotnet/runtime:10.0`). Referencia solo `Broadcast.Protocols`.
- **`simulators/`**: perfiles declarativos JSON (`bmd-videohub-40x40.json`, `bmd-videohub-chaos.json`, `probel-sirius-32x32.json`, `tsl-multiviewer-v5.json`) y escenario `studio-a.json`.
- **`tests/Broadcast.Tests`**: xUnit + `Microsoft.AspNetCore.Mvc.Testing` (`10.0.*`) + `Microsoft.AspNetCore.SignalR.Client` (`10.0.*`). Fakes en `Fakes/`.
- **Raíz**: `BroadcastMonitor.sln`, `AGENTS.md`, `SPEC_CORE.md`, `README.md`, `run.ps1`, `Dockerfile` (multi-stage Node 22 + .NET 10 SDK + ASP.NET 10 runtime), `docker-compose.yml` (`./data:/app/data`, `./profiles:/app/profiles:ro`), `.dockerignore`.

## ADRs (Decisiones Arquitectónicas)

- **ADR-01 (DIP Scheduler)**: `IPollingScheduler` vive en `Broadcast.Contracts` para que `Broadcast.Drivers` programe sondeo sin referenciar `Broadcast.Infrastructure`.
- **ADR-02 (SNMP declarativo)**: Prohibidos OIDs literales (`1.3.6.1...`) en `.cs`. Esquema `metrics` (`get`/`walk`, `scale`, `enumMap`, `alarmRule`) compatible con `parameters`/`alarms` de `generic-mib2.json`.
- **ADR-03 (Videohub FIFO)**: `ACK` confirma aceptación, no aplicación de ruta. Ventana acotada a 4 comandos en vuelo y flush completo en timeout para evitar desfase off-by-one.
- **ADR-04 (API desacoplada)**: `EventBusBridgeService` suscrito a `IEventBus.SubscribeAllAsync` actualiza `IMonitoringStateStore`, persiste alarmas/estados en SQLite y difunde vía SignalR.
- **ADR-05 (Endpoints y simulación)**: `/api/devices/{id}/take` y `/api/alarms/{id}/ack` expuestos junto a `/crosspoints/route` y `/acknowledge`. Simulación dev activa en `Development` salvo `Simulation:Enabled=false`.
- **ADR-06 (Configuración real y hot-reload)**: `AppDbContext` gestiona `DeviceConfigurations`. `DriverFactory` registra tipos dinámicamente (sin hardcodear en `Program.cs`) y valida `ProfilePath` contra path traversal. `DeviceManagerService` auto-arranca habilitados al iniciar y aplica CRUD en caliente sin reiniciar la API.
- **ADR-07 (Reconexión Videohub y simulador TCP)**: `VideohubDriver` ignora `TimeoutException` en lectura ociosa, levanta alarma `CONNECTION_LOST` (`Critical`) al caer el socket, reintenta `ConnectAsync` con `_reconnectDelay` + backoff del transporte y la limpia (`AlarmClearedEvent`) al reconectar. Validado contra `tools/Broadcast.Simulators`.
- **ADR-08 (Extensibilidad OCP con Pro-Bel SW-P-08)**: `Swp08Codec` y `Swp08Driver` se añadieron y registraron únicamente en `Protocols`, `Drivers` y `DriverFactory` con **0 cambios** en `Broadcast.Api` y `web/`, confirmando ISP (`IRouterControl`) y carga dinámica.
- **ADR-09 (Histórico en lote, retención y gráficas `recharts`)**: `TelemetryRecorderService` desacopla el `IEventBus` de SQLite con un canal bounded (`DropOldest`) y flush por tamaño/ventana (`MaxBatchSize = 50`, `FlushInterval = 1s`). `AcknowledgeAlarmAsync` publica `AlarmAcknowledgedEvent` para el histórico sin duplicar el broadcast SignalR existente. `RetentionCleanupService` purga registros > `Retention:Days` (default 30) con `ExecuteDeleteAsync`. La UI añade `DeviceDetailPanel.tsx` (`recharts`, ventanas `15m`/`1h`/`24h` + log histórico de alarmas).
- **ADR-10 (Matriz XY genérica y topología `@xyflow/react`)**: `RouterMatrixPanel.tsx` renderiza una cuadrícula XY con etiquetas reales y *Take* directo para cualquier `IRouterControl`. `TopologyView.tsx` mantiene `useMonitoringHub` vivo en `App.tsx`, conserva posiciones arrastradas durante actualizaciones en tiempo real y persiste el grafo en SQLite (`TopologyLayouts`) vía `GET/PUT /api/topology`.
- **ADR-11 (Contenedorización single-container)**: En producción, `Broadcast.Api` sirve el `dist` de React desde `wwwroot` (con `Map("/api/{**slug}", 404)` antes de `MapFallbackToFile("index.html")`) y crea el directorio padre del archivo SQLite si no existe. `docker-compose.yml` monta `./data:/app/data` y `./profiles:/app/profiles:ro`.
- **ADR-12 (Capacidad `ITallyDisplay` y TSL UMD v3.1/v5.0)**: `TslUmdCodec` (puerto `40001`, basado en `_ref/tsl-umd`, eliminado tras verificar) soporta v3.1 (18B fijos, `0x80+addr`, brillo bits 4..5, tallies 0..3, ASCII `0x20..0x7E`) y v5.0 (LE 12B+texto, máx. 2048B pre-DLE/STX, ASCII/UTF-16LE, `DLE/STX` `0xFE 0x02`). `UdpTransport` opera sin `Connect` para escuchar cualquier remitente en `LocalPort`. `TslUmdDriver` se registra dinámicamente en `DriverFactory` y difunde `TallyChangedEvent` por SignalR sin acoplar `Broadcast.Api`.
- **ADR-13 (Simuladores configurables y perfil Docker Compose)**: Las 4 fases de simuladores (`simulators/*.json`, `--preset`/`--scenario`, `FaultInjector` y `tools/Broadcast.Simulators/Dockerfile`) viven aisladas en `tools/` sin tocar `src/`. `broadcast-simulators` se activa solo con `--profile simulators` y usa `SIMULATOR_BIND_ADDRESS=0.0.0.0` (manteniendo `127.0.0.1` en local).
- **ADR-14 (AMWA NMOS IS-04 v1.3 + IS-05 v1.1 como `IRouterControl`)**: `IHttpRestTransport` + `HttpRestTransport` abstraen REST con timeouts explícitos e inyección de `HttpMessageHandler`. `NmosRouterDriver` mantiene índices estables para senders/receivers descubiertos, descarga SDP (`manifest_href` o fallback `/transportfile`), activa inmediatamente vía `PATCH /staged` y emite `RouterInventoryChangedEvent`, `CrosspointChangedEvent`, `CONNECTION_LOST` y `NMOS_ROUTE_FAILED` con **0 cambios** en `Broadcast.Api` y `web/`. Registrado dinámicamente en `DriverFactory` como `"Nmos"`; listado en `docs/DRIVERS_BACKLOG.md`.

## Pitfalls Conocidos

- **.NET 10 SDK en Windows**: usar `dotnet new sln --format sln`; fijar paquetes EF Core / Mvc.Testing / SignalR.Client a `--version 10.0.*` (NuGet resuelve `11.0.x` por defecto).
- **SharpSnmpLib**: `Lextm.SharpSnmpLib.Messaging.TimeoutException` colisiona con `System.TimeoutException`; cualificar explícitamente.
- **EF Core + SQLite**: usar `DateTimeOffsetToBinaryConverter` para `ORDER BY` en SQLite. En `WebApplicationFactory`, usar `Mode=Memory;Cache=Shared` con conexión keep-alive (una sola `SqliteConnection` compartida entre `BackgroundService` y HTTP falla por concurrencia).
- **SignalR en `TestServer`**: usar `HttpTransportType.LongPolling` con `factory.Server.CreateHandler()`.
- **Race en tests Videohub**: en `FakeTransport.OnSendAsync`, emitir la actualización `VIDEO OUTPUT ROUTING:` antes de `ACK\n\n` si el test valida el cuerpo inmediato de la respuesta HTTP.
- **Script `run.ps1` en Windows**: usar `taskkill.exe /PID <pid> /T /F` para terminar procesos hijos (`Broadcast.Api.exe` y Vite `node.exe`).
- **Sandbox Windows**: `dotnet` falla al leer `C:\ProgramData\dotnet\workloads\...\default.json` en sandbox; requiere ejecución fuera de sandbox cuando aplique. `npm run build` sí funciona dentro del sandbox.
- **`BackgroundService` + `IEventBus` en tests**: suscribirse síncronamente en `StartAsync` (y liberar `_subscriptionCts` con `Interlocked.Exchange` en `StopAsync`) evita perder eventos publicados inmediatamente tras `StartAsync` y carreras `NullReferenceException` al detener el host.
- **Migraciones SQLite ligeras**: `EnsureCreated()` no añade tablas nuevas a un `broadcast_monitor.db` existente; mantener `CREATE TABLE IF NOT EXISTS` en `Program.cs`.
- **`@xyflow/react` v13**: usa `forceColorMode="dark"` (no `colorMode`) y `NodeChangeset`/`EdgeChangeset` en `onNodesChange`/`onEdgesChange`; detectar cambios de posición/borrado vía `onNodeDragStop` y `onEdgesDelete`, y declarar `NODE_TYPES` fuera del componente.
