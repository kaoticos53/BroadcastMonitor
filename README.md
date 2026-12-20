# BroadcastMonitor

Plataforma modular de control y monitorización en tiempo real de equipos broadcast (matrices de vídeo, multiviewers, servidores y hardware genérico vía SNMP, TCP, UDP y puerto Serie).

Construida con **Clean Architecture y SOLID estrictos** (.NET 10 / C#, SignalR, `System.Threading.Channels`, EF Core + SQLite) y frontend **React + TypeScript + Vite**.

---

## Estructura del Repositorio

| Ruta | Descripción |
| :--- | :--- |
| `src/Broadcast.Core` | Records y enums canónicos puros (`Device`, `DeviceConfiguration`, `Parameter`, `Alarm`, `Crosspoint`, `Command`, `RouterPort`, `ConnectionState`). |
| `src/Broadcast.Contracts` | Interfaces segregadas por capacidad (`ITransport`, `ISnmpTransport`, `IProtocolCodec<T>`, `IDeviceDriver`, `ITelemetryProvider`, `IAlarmSource`, `IRouterControl`, `IEventBus`, `IPollingScheduler`, `IDriverFactory`, `IDeviceManager`) y eventos de dominio. |
| `src/Broadcast.Transports` | Transportes de bajo nivel (`TcpTransport`, `UdpTransport`, `SerialTransport`, `SnmpTransport`) con timeouts, `CancellationToken` y reconexión con backoff exponencial. |
| `src/Broadcast.Protocols` | Codecs puros sin estado de red (`VideohubCodec`, `SnmpProfileParser`, `SnmpProfileMapper`). |
| `src/Broadcast.Drivers` | Drivers canónicos (`VideohubDriver`, `SnmpGenericDriver`, `SnmpDeviceDriver` y simuladores `SimulatedRouterDriver` / `SimulatedTelemetryDriver`). |
| `src/Broadcast.Infrastructure` | `InMemoryEventBus` (Channels), `PollingScheduler` (`PeriodicTimer`), `DriverFactory`, `SnmpProfileLoader`, registro/estado en memoria y persistencia SQLite (`AppDbContext`). |
| `src/Broadcast.Api` | Minimal APIs, `MonitoringHub` (SignalR), `EventBusBridgeService`, `DeviceManagerService` (auto-arranque y hot-reload desde SQLite) y simulación dev. |
| `tools/Broadcast.Simulators` | Simulador TCP local de consola para emular una matriz **Blackmagic Videohub** (puerto `9990`). |
| `profiles/` | Perfiles SNMP declarativos en JSON (`generic-mib2.json`, `windows-lhm.json`). Ningún OID se hardcodea en C#. |
| `web/` | Cliente SPA en React 19 + TypeScript + Vite + `@microsoft/signalr`. |
| `tests/Broadcast.Tests` | Pruebas unitarias y de integración con xUnit, `WebApplicationFactory` y cliente SignalR real. |
| `.ai/` | Memoria persistente, estado actual, specs SDD y resúmenes de sesión para agentes IA. |

---

## Requisitos Previos

- **.NET 10 SDK**
- **Node.js** y **npm** (para el frontend en `web/`)
- **PowerShell** (`pwsh` / Windows PowerShell) para usar `run.ps1`

---

## Compilación

### Backend (.NET 10)
```powershell
dotnet build BroadcastMonitor.sln
```

### Frontend (React + TypeScript + Vite)
```powershell
npm install --prefix web
npm run build --prefix web
```

---

## Ejecución

### Opción 1: Arranque y parada rápidos (recomendado en Windows)

Inicia el backend (`http://localhost:5000`) y el frontend (`http://localhost:5173`) en segundo plano y guarda los logs en `logs/`:

```powershell
.\run.ps1
```

Para detener ambos procesos (incluyendo procesos hijos `dotnet`/`node`):

```powershell
.\run.ps1 -stop
```

### Opción 2: Arranque manual en dos terminales

**Terminal 1 — Backend API (`http://localhost:5000`):**
```powershell
dotnet run --project src/Broadcast.Api --launch-profile http
```

**Terminal 2 — Frontend UI (`http://localhost:5173`):**
```powershell
npm run dev --prefix web
```

> En modo `Development`, el backend arranca automáticamente dos equipos simulados (`sim-router-1` y `sim-server-1`) para visualizar telemetría, alarmas y conmutaciones desde el primer segundo. Para desactivarlos:
> ```powershell
> dotnet run --project src/Broadcast.Api --launch-profile http -- --Simulation:Enabled=false
> ```

---

## Simulador TCP de Blackmagic Videohub

Para probar el ciclo real de conexión TCP, conmutación (`Take`), alarma `CONNECTION_LOST` por caída de socket y reconexión automática sin hardware físico:

```powershell
dotnet run --project tools/Broadcast.Simulators
```

También admite un puerto personalizado:
```powershell
dotnet run --project tools/Broadcast.Simulators -- --port 9991
```

**Controles interactivos en consola:**
- **`[D]`**: cierra todos los clientes y detiene el listener (simula caída de red/equipo).
- **`[R]`**: vuelve a escuchar en el mismo puerto (valida reconexión automática y limpieza de alarma).
- **`[S]`**: muestra el estado actual y la tabla de crosspoints.
- **`[Q]`**: cierra el simulador.

Para conectarlo desde la UI web: abre **Manage** en el panel de dispositivos, crea un equipo con `DriverType: Videohub`, `Host: 127.0.0.1`, `Port: 9990` y `Enabled: true`.

---

## Pruebas Automatizadas

Ejecutar toda la suite de tests (unitarios + integración API/SignalR/SQLite + simulador TCP):

```powershell
dotnet test BroadcastMonitor.sln
```

Si ya compilaste previamente:

```powershell
dotnet test BroadcastMonitor.sln --no-build
```

Ejecutar solo una clase o test concreto:

```powershell
dotnet test BroadcastMonitor.sln --filter VideohubTcpSimulatorIntegrationTests
dotnet test BroadcastMonitor.sln --filter SnmpGenericDriverTests
```

---

## Endpoints Principales y Tiempo Real

### Minimal API (`/api`)
- `GET /api/health` — estado de la API.
- `GET /api/devices` — inventario con `ConnectionState` y capacidades segregadas (`RouterControl`, `TelemetryProvider`, `AlarmSource`).
- `GET /api/devices/{id}/parameters` — snapshot de telemetría (`?refresh=true` fuerza sondeo en equipos `ITelemetryProvider`).
- `GET /api/devices/{id}/ports` y `GET /api/devices/{id}/crosspoints` — puertos y rutas de equipos `IRouterControl`.
- `POST /api/devices/{id}/take` *(alias: `/crosspoints/route`)* — conmuta un crosspoint (`409 Conflict` si el destino está bloqueado).
- `POST /api/devices/{id}/commands` — envía comandos al driver activo.
- `GET /api/alarms` — lista alarmas con filtros opcionales `?deviceId=` y `?state=Active|Acked|Cleared`.
- `POST /api/alarms/{id}/ack` *(alias: `/acknowledge`)* — reconoce una alarma activa.

### Configuración Persistente en SQLite (`/api/config`)
- `GET /api/config/devices` — lista configuraciones guardadas en `DeviceConfigurations`.
- `POST /api/config/devices` — crea una configuración y arranca el driver en caliente si `enabled: true`.
- `PUT /api/config/devices/{id}` — actualiza/habilita/deshabilita y recarga el driver en caliente.
- `DELETE /api/config/devices/{id}` — detiene el driver y elimina la configuración.
- `GET /api/config/profiles` — enumera los perfiles SNMP JSON disponibles en `profiles/`.
- `GET /api/config/drivers` — lista los tipos de driver registrados dinámicamente en `IDriverFactory`.

### SignalR
- Hub: **`/hubs/monitoring`**
- Eventos difundidos: `ParameterChanged`, `AlarmRaised`, `AlarmCleared`, `AlarmAcknowledged`, `CrosspointChanged`, `ConnectionStateChanged`.

---

## Perfiles SNMP (`/profiles`)

Los equipos SNMP se definen mediante archivos JSON declarativos en `profiles/`:
- `profiles/generic-mib2.json`: ejemplo MIB-II estándar (RFC 1213).
- `profiles/windows-lhm.json`: ejemplo con esquema `metrics` (`get`/`walk`, `scale`, `unit`, `enumMap` y `alarmRule`).

---

## Documentación Adicional

- [AGENTS.md](AGENTS.md) — reglas obligatorias de arquitectura Clean/SOLID, prohibiciones, metodología SDD/TDD y sistema de memoria.
- [SPEC_CORE.md](SPEC_CORE.md) — alcance del MVP, entidades canónicas y flujo de datos.
- [.ai/CURRENT_STATE.md](.ai/CURRENT_STATE.md) y [.ai/MEMORY.md](.ai/MEMORY.md) — estado actual, mapa por capas, ADRs y pitfalls conocidos.
