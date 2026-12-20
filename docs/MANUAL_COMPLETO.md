# Manual de Uso Completo — BroadcastMonitor

> **Versión auditada sobre el repositorio**: rama `master` (commit `495a187`) — .NET 10, React 19 + TypeScript + Vite, SQLite (EF Core), SignalR, perfiles SNMP declarativos (`profiles/`), AMWA NMOS IS-04 v1.3 / IS-05 v1.1, TSL UMD v3.1/v5.0, laboratorio `tools/Broadcast.Simulators`, Docker Compose y CI.
>
> Documento compilado automáticamente a partir de los 9 capítulos de `docs/manual/`, listo para lectura continua o exportación a PDF.

---

## Índice General

- [Capítulo 1 — Introducción y Arquitectura](#capítulo-1--introducción-y-arquitectura)
- [Capítulo 2 — Instalación y Despliegue](#capítulo-2--instalación-y-despliegue)
- [Capítulo 3 — Interfaz Web de Operación](#capítulo-3--interfaz-web-de-operación)
- [Capítulo 4 — Configuración de Equipos y Drivers](#capítulo-4--configuración-de-equipos-y-drivers)
- [Capítulo 5 — Matriz XY, Lock/Unlock, Salvos y Tally/UMD](#capítulo-5--matriz-xy-lockunlock-salvos-y-tallyumd)
- [Capítulo 6 — Sinópticos y Flujo de Señal](#capítulo-6--sinópticos-y-flujo-de-señal)
- [Capítulo 7 — Alarmas, Telemetría e Históricos](#capítulo-7--alarmas-telemetría-e-históricos)
- [Capítulo 8 — Perfiles SNMP Declarativos](#capítulo-8--perfiles-snmp-declarativos)
- [Capítulo 9 — Seguridad, Simuladores, Mantenimiento y Anexos](#capítulo-9--seguridad-simuladores-mantenimiento-y-anexos)

---

# Capítulo 1 — Introducción y Arquitectura

**BroadcastMonitor** es una plataforma modular de control y monitorización en tiempo real para entornos broadcast (salas técnicas, MCR y laboratorios IP/SDI). Permite operar y supervisar desde una única interfaz web:

- Matrices de vídeo/audio **SDI** mediante **Blackmagic Videohub** y **Pro-Bel SW-P-08**.
- Flujos **IP SMPTE ST 2110** mediante **AMWA NMOS (IS-04 v1.3 / IS-05 v1.1)**.
- Indicadores de señalización **Tally / UMD** mediante **TSL UMD (v3.1 y v5.0)**.
- Servidores, SAI/UPS, switches de red y hardware genérico mediante **SNMP v1/v2c** basado en perfiles JSON declarativos (sin OIDs literales en código C#).
- Dispositivos simulados integrados (`SimulatedRouter`, `SimulatedTelemetry`) y un laboratorio externo de simuladores (`tools/Broadcast.Simulators`).

---

## 1.1 Arquitectura Clean Architecture en 7 proyectos

El backend está desarrollado en **.NET 10 / C#** y se divide estrictamente en 7 proyectos bajo `src/`, más las pruebas unitarias y de integración en `tests/Broadcast.Tests` y el frontend React 19 + TypeScript + Vite en `web/`. Ninguna capa puede invertir el sentido de las dependencias ni saltarse su responsabilidad.

| Proyecto | Responsabilidad exclusiva | Dependencias permitidas |
| :--- | :--- | :--- |
| `Broadcast.Core` | Exclusivamente `record`s y `enum`s canónicos del dominio. Cero E/S, red o paquetes externos. | Ninguna (solo BCL de .NET) |
| `Broadcast.Contracts` | Interfaces segregadas por capacidad (ISP), eventos de dominio y contratos de persistencia. | `Broadcast.Core` |
| `Broadcast.Transports` | Movimiento de bytes y conexiones (`TcpTransport`, `UdpTransport`, `SerialTransport`, `SnmpTransport`, `HttpRestTransport`, `WebSocketClientFactory`) con timeouts, `CancellationToken` y reconexión exponencial. | `Broadcast.Core`, `Broadcast.Contracts`, `Lextm.SharpSnmpLib` (`12.5.11`), `System.IO.Ports` (`11.0.1`) |
| `Broadcast.Protocols` | Codecs puros y sin estado de red (`VideohubCodec`, `Swp08Codec`, `TslUmdCodec`, `NmosJsonCodec`, `SnmpProfileParser`), 100 % testeables con bytes o texto en memoria. | `Broadcast.Core`, `Broadcast.Contracts` |
| `Broadcast.Drivers` | Ensambla transporte + codec y traduce al dominio canónico. Implementa `IDeviceDriver` más solo las capacidades reales del equipo. | `Broadcast.Core`, `Broadcast.Contracts`, `Broadcast.Protocols` |
| `Broadcast.Infrastructure` | `InMemoryEventBus` (`System.Threading.Channels`), `PollingScheduler`, `DriverFactory`, `InMemoryDeviceRegistry`, `TelemetryRecorderService`, `RetentionCleanupService` y persistencia EF Core + SQLite. | `Broadcast.Core`, `Broadcast.Contracts`, `Broadcast.Transports`, `Broadcast.Drivers`, EF Core SQLite (`10.0.*`) |
| `Broadcast.Api` | Composición DI, Minimal APIs REST, `MonitoringHub` (SignalR), `EventBusBridgeService`, `DeviceManagerService` y seguridad JWT/API Key. Nunca abre sockets ni usa `ITransport`. | `Broadcast.Core`, `Broadcast.Contracts`, `Broadcast.Infrastructure` (y registro DI de `Transports`/`Protocols`/`Drivers`) |

---

## 1.2 Flujo de datos y arquitectura

Toda la telemetría, alarmas, cambios de crosspoint, inventario dinámico y tallies fluyen desde el hardware hacia la interfaz de usuario pasando por `IEventBus` (`InMemoryEventBus`), mientras que las acciones de control siguen el camino inverso a través de contratos segregados (`IRouterControl`, `IRouterLockControl`, `ITallyDisplay`, `IAlarmSource`).

```mermaid
flowchart LR
    HW["Equipo Broadcast (TCP / UDP / HTTP / WS / SNMP)"]
    TR["Broadcast.Transports (Bytes, timeouts, reconexion)"]
    PR["Broadcast.Protocols (Codecs puros)"]
    DR["Broadcast.Drivers (Dominio canonico + ISP)"]
    EB["IEventBus (System.Threading.Channels)"]
    BR["EventBusBridgeService + TelemetryRecorderService"]
    DB["SQLite (EF Core)"]
    HUB["SignalR MonitoringHub (/hubs/monitoring)"]
    WEB["Frontend React + TypeScript (Vite)"]

    HW --> TR
    TR --> PR
    PR --> DR
    DR --> EB
    EB --> BR
    BR --> DB
    BR --> HUB
    HUB --> WEB
    WEB -. "REST API /api/*" .-> DR
```

---

## 1.3 Capacidades segregadas (Principio ISP)

En `BroadcastMonitor` está **prohibido** utilizar una interfaz monolítica `IDevice`. Cada driver implementa `IDeviceDriver` más únicamente las interfaces de capacidad que realmente soporta su protocolo. El registro en memoria (`InMemoryDeviceRegistry`) resuelve automáticamente la lista de capacidades expuestas al frontend:

| Capacidad reportada | Interfaz en `Broadcast.Contracts` | Qué habilita en API y UI |
| :--- | :--- | :--- |
| `TelemetryProvider` | `ITelemetryProvider` | Sondeo bajo demanda (`GET /api/devices/{id}/parameters?refresh=true`), `ParametersPanel` y gráficas en `DeviceDetailPanel`. |
| `AlarmSource` | `IAlarmSource` | Publicación y reconocimiento de alarmas en el driver (`AlarmConsole`). |
| `RouterControl` | `IRouterControl` | Puertos, crosspoints, `Take` (`/api/devices/{id}/take` y `/crosspoints/route`), `RouterMatrixPanel` y salvos. |
| `RouterLockControl` | `IRouterLockControl` | Bloqueo y desbloqueo de salidas (`POST /api/devices/{id}/outputs/{index}/lock` y `/unlock`) en `RouterMatrixPanel`. |
| `TallyDisplay` | `ITallyDisplay` | Lectura y envío de textos/tallies UMD (`GET/POST /api/devices/{id}/tallies`) en `TallyDisplayPanel`. |

> **Nota de diseño**: tanto `Broadcast.Api` como `web/` deciden qué botones y paneles mostrar consultando estas capacidades, nunca haciendo comprobaciones por tipo concreto (`if (device is ...)`).

---

## 1.4 Entidades canónicas del dominio (`Broadcast.Core`)

Los tipos base definidos en `Broadcast.Core` son inmutables (`record` / `enum`) y sirven de lenguaje común entre todas las capas:

- **Equipos y estado**: `Device`, `DeviceConfiguration`, `ConnectionState` (`Disconnected`, `Connecting`, `Connected`, `Reconnecting`, `Faulted`).
- **Telemetría y comandos**: `Parameter`, `Command`.
- **Alarmas**: `Alarm`, `AlarmSeverity` (`Ok`, `Warning`, `Critical`, `Unknown`), `AlarmState` (`Active`, `Acked`, `Cleared`).
- **Enrutamiento y macros**: `RouterPort`, `Crosspoint`, `RoutingSalvo`, `SalvoEntry`.
- **Tally / UMD**: `UmdUpdate`, `TallyState`.
- **Sinópticos**: `TopologyLayout`.
- **Seguridad y auditoría**: `UserRole` (`Viewer`, `Operator`, `Admin`), `AuditLogEntry`.

---

## 1.5 Reglas fundamentales del repositorio

Antes de ampliar o personalizar la plataforma conviene conocer las tres reglas que garantizan su mantenibilidad (recogidas en `AGENTS.md`):

1. **Cero OIDs SNMP en C#**: cualquier equipo SNMP se describe únicamente con un archivo JSON declarativo dentro de `profiles/`.
2. **Protocolos fieles a especificación**: los codecs propietarios se implementan a partir de documentación o repositorios oficiales verificados, cubiertos por tests deterministas en `tests/Broadcast.Tests`.
3. **Verificación obligatoria**: cualquier cambio de código .NET debe pasar `dotnet build` y `dotnet test` (actualmente **130/130** pruebas aprobadas) y, si afecta a `web/`, también `npm run build`.

---

# Capítulo 2 — Instalación y Despliegue

**BroadcastMonitor** puede ejecutarse de tres formas: arranque automático local con PowerShell (`run.ps1`), arranque manual en dos terminales (backend + frontend en desarrollo) o despliegue contenedorizado con **Docker Compose** (incluyendo un laboratorio opcional de simuladores).

---

## 2.1 Requisitos previos

| Entorno | Requisitos |
| :--- | :--- |
| **Ejecución local** | **.NET 10 SDK**, **Node.js 22+** y **npm** (PowerShell opcional para `run.ps1`). |
| **Despliegue Docker** | **Docker Engine** y **Docker Compose v2** (`docker compose`). No requiere instalar .NET ni Node en el anfitrión. |

---

## 2.2 Comparativa de topologías de despliegue

```mermaid
flowchart TD
    subgraph LOCAL["Modo Local (Desarrollo)"]
        PS["run.ps1 / 2 terminales"]
        API_L["Broadcast.Api (http://localhost:5000)"]
        WEB_L["Vite Dev Server (http://localhost:5173)"]
        DB_L["broadcast_monitor.db"]
        PROF_L["profiles/*.json"]
        WEB_L -- "Proxy /api y /hubs" --> API_L
        API_L --> DB_L
        API_L --> PROF_L
    end

    subgraph DOCKER["Modo Docker Compose"]
        APP_D["Servicio app (http://localhost:8080)"]
        VOL_DATA["Volumen ./data:/app/data (broadcast.db)"]
        VOL_PROF["Volumen ./profiles:/app/profiles:ro"]
        SIM_D["Perfil simulators (9990, 8910, 8010, 40001)"]
        VOL_SIM["Volumen ./simulators:/app/simulators:ro"]
        APP_D --> VOL_DATA
        APP_D --> VOL_PROF
        APP_D -. "Red interna Docker" .-> SIM_D
        SIM_D --> VOL_SIM
    end
```

---

## 2.3 Arranque rápido en Windows (`run.ps1`)

El script `run.ps1` de la raíz compila (si es necesario), levanta `Broadcast.Api` y el servidor de desarrollo de Vite en segundo plano, guarda sus PIDs en `.broadcastmonitor.run.json` y redirige la salida a `logs/`.

```powershell
# Iniciar backend (http://localhost:5000) y frontend (http://localhost:5173)
.\run.ps1

# Detener ambos procesos de forma limpia (usa taskkill.exe /PID <pid> /T /F)
.\run.ps1 -stop
```

| Archivo generado | Propósito |
| :--- | :--- |
| `.broadcastmonitor.run.json` | Estado de ejecución y PIDs activos gestionados por `run.ps1`. |
| `logs/api.log` y `logs/api.err.log` | Salida estándar y errores de `Broadcast.Api`. |
| `logs/web.log` y `logs/web.err.log` | Salida estándar y errores del servidor Vite (`web/`). |

Comprobación rápida de salud:

```powershell
Invoke-RestMethod http://localhost:5000/api/health
```

---

## 2.4 Arranque manual (Windows, Linux o macOS)

Si prefieres controlar cada proceso por separado:

1. **Terminal 1 — Backend (`Broadcast.Api`)**:
   ```bash
   dotnet run --project src/Broadcast.Api
   ```
   Escucha por defecto en `http://localhost:5000`. Para arrancar sin los dispositivos simulados integrados en desarrollo, añade `--Simulation:Enabled=false`:
   ```bash
   dotnet run --project src/Broadcast.Api -- --Simulation:Enabled=false
   ```

2. **Terminal 2 — Frontend (`web/`)**:
   ```bash
   cd web
   npm install
   npm run dev
   ```
   Disponible en `http://localhost:5173`. Vite actúa como proxy automático para `/api` y `/hubs` (WebSocket de SignalR) hacia `http://localhost:5000`.

3. **Compilación y tests manuales**:
   ```bash
   dotnet build
   dotnet test
   npm run build --prefix web
   ```

---

## 2.5 Despliegue con Docker Compose

El `Dockerfile` de la raíz utiliza 3 etapas (*multi-stage*):
1. `node:22-alpine`: compila `web/` (`npm ci` + `npm run build`).
2. `mcr.microsoft.com/dotnet/sdk:10.0`: compila y publica `Broadcast.Api` incrustando `web/dist` en `wwwroot`.
3. `mcr.microsoft.com/dotnet/aspnet:10.0`: imagen final ligera de ejecución que sirve API, SignalR y SPA React en el puerto **8080**.

### Solo aplicación principal

```bash
docker compose up -d --build
```

Abre `http://localhost:8080` en el navegador.

### Aplicación + laboratorio de simuladores (`studio-a.json`)

El `docker-compose.yml` define un perfil opcional `simulators` basado en `tools/Broadcast.Simulators/Dockerfile` que arranca el escenario `simulators/studio-a.json` con los 4 equipos simulados (`Videohub 40x40`, `Pro-Bel Sirius 32x32`, `TSL UMD v5` y `NMOS ST 2110`).

```bash
docker compose --profile simulators up -d --build
```

| Servicio | Puertos expuestos | Volúmenes montados |
| :--- | :--- | :--- |
| `app` (`Broadcast.Api` + `web/`) | `8080` (HTTP + WS + SPA) | `./data:/app/data` (SQLite), `./profiles:/app/profiles:ro` (JSON SNMP) |
| `broadcast-simulators` (perfil `simulators`) | `9990` (Videohub TCP), `8910` (SW-P-08 TCP), `8010` (NMOS HTTP/WS), `40001/tcp` y `40001/udp` (TSL UMD) | `./simulators:/app/simulators:ro` (perfiles y escenarios JSON) |

> **Tip**: dentro de la red Docker, al dar de alta un equipo simulado desde la UI de `app`, usa como **Host** el nombre del servicio `broadcast-simulators` (en lugar de `localhost`).

Para detener los contenedores conservando la base de datos en `./data`:

```bash
docker compose --profile simulators down
```

---

## 2.6 Referencia de configuración (`appsettings.json` y entorno)

El archivo `src/Broadcast.Api/appsettings.json` contiene todas las claves de configuración por defecto:

```json
{
  "Logging": {
    "LogLevel": {
      "Default": "Information",
      "Microsoft.AspNetCore": "Warning"
    }
  },
  "AllowedHosts": "*",
  "ConnectionStrings": {
    "BroadcastDb": "Data Source=broadcast_monitor.db"
  },
  "Retention": {
    "Days": 30,
    "CleanupInterval": "01:00:00"
  },
  "TelemetryRecorder": {
    "MaxBatchSize": 50,
    "FlushInterval": "00:00:01",
    "BufferCapacity": 4096
  },
  "Auth": {
    "Enabled": false,
    "SigningKey": "",
    "TokenLifetimeMinutes": 480,
    "Users": [],
    "ApiKeys": []
  }
}
```

Variables de entorno utilizadas en `docker-compose.yml`:

| Variable de entorno | Valor en Docker | Descripción |
| :--- | :--- | :--- |
| `ASPNETCORE_ENVIRONMENT` | `Production` | Activa el servicio de archivos estáticos desde `wwwroot` y fallback SPA. |
| `ASPNETCORE_URLS` | `http://+:8080` | Dirección y puerto de escucha HTTP. |
| `ConnectionStrings__BroadcastDb` | `Data Source=/app/data/broadcast.db` | Ruta de la base de datos SQLite persistente. |
| `Broadcast__ProfilesDirectory` | `/app/profiles` | Carpeta donde `SnmpProfileLoader` y `/api/config/profiles` buscan perfiles JSON. |
| `Retention__Days` | `30` | Días de retención de `TelemetrySamples`, `AlarmHistory` y `AuditLogs`. |
| `SIMULATOR_BIND_ADDRESS` | `0.0.0.0` | Interfaz de escucha dentro del contenedor `broadcast-simulators` (equivale a `--bind`). |

---

# Capítulo 3 — Interfaz Web de Operación

El frontend (`web/`) está construido con **React 19**, **TypeScript**, **Vite** y `@microsoft/signalr`. Mantiene una única conexión persistente contra `/hubs/monitoring` en `App.tsx`, de modo que el estado de equipos, alarmas, crosspoints, inventario y tallies se actualiza en tiempo real sin cambiar de pestaña ni recargar la página.

---

## 3.1 Estructura general de la pantalla

```mermaid
flowchart TD
    BAR["StatusBar (SignalR, Alarmas activas, Last event, Usuario/Rol, Refresh)"]
    TABS["Navegacion principal (Operations / Signal Flow / Audit Log)"]
    SIDE["DeviceList (Devices N, Manage, + Quick, badges ConnectionState)"]

    BAR --> TABS
    TABS --> OP["Vista Operations"]
    TABS --> TOPO["Vista Signal Flow (TopologyView)"]
    TABS --> AUDIT["Vista Audit Log (AuditLogPanel)"]

    OP --> SIDE
    OP --> PARAMS["ParametersPanel (TelemetryProvider)"]
    OP --> DETAIL["DeviceDetailPanel (Telemetry Charts / Alarm History)"]
    OP --> MATRIX["RouterMatrixPanel (si RouterControl)"]
    OP --> SALVO["SalvoPanel (Routing Salvos)"]
    OP --> TALLY["TallyDisplayPanel (si TallyDisplay)"]
    OP --> ALARMS["AlarmConsole (Filtros y ACK)"]

    SIDE -. "Boton Manage" .-> CFG["Modal DeviceConfigModal"]
    BAR -. "Boton Sign In" .-> LOGIN["Modal LoginModal"]
```

---

## 3.2 Barra superior (`StatusBar`)

Siempre visible en la parte superior, muestra de izquierda a derecha:

- **Identidad**: `BroadcastMonitor` y subtítulo `MCR Control & Real-Time Telemetry`.
- **Estado de SignalR**: indicador dinámico con los textos `SignalR Connected`, `SignalR Connecting…`, `SignalR Reconnecting…` o `SignalR Disconnected`.
- **Resumen de alarmas**: `Active Alarms:` con el contador en tiempo real.
- **Último evento recibido**: `Last event:` para confirmar visualmente la actividad del bus.
- **Control de sesión** (cuando `Auth:Enabled` es `true`): botón `Sign In` o pill con usuario y rol actual (`Viewer`, `Operator`, `Admin`) junto a `Sign Out`.
- **Sincronización manual**: botón `Refresh` para recargar snapshot completo de dispositivos, alarmas y parámetros desde la API REST.

---

## 3.3 Navegación por pestañas

El selector principal permite alternar entre tres vistas:

1. **`Operations`**: consola diaria de monitorización y control con lista de dispositivos, parámetros, gráficas, matriz XY, salvos, tallies y consola de alarmas.
2. **`Signal Flow`**: editor visual de topología y sinópticos basado en `@xyflow/react` (detallado en el [Capítulo 6](#capítulo-6--sinópticos-y-flujo-de-señal)).
3. **`Audit Log`**: registro de auditoría de operaciones de control, configuración y accesos con filtros por acción y actor (`AuditLogPanel`, detallado en el [Capítulo 9](#capítulo-9--seguridad-simuladores-mantenimiento-y-anexos)).

---

## 3.4 Barra lateral de dispositivos (`DeviceList`)

Encabezada por `Devices (N)`, concentra dos acciones de alta:

- **`Manage`**: abre `DeviceConfigModal`, conectado al CRUD persistente en SQLite (`/api/config/devices`) y gestionado en caliente por `DeviceManagerService` (recomendado para cualquier equipo real o simulador).
- **`+ Quick`**: alta rápida directa mediante `POST /api/devices` (útil para registrar rápidamente una ficha sin crear configuración de driver).

Cada tarjeta de equipo muestra:
- Nombre, identificador, protocolo y endpoint.
- Badge de `ConnectionState`: `Connected`, `Connecting`, `Reconnecting`, `Disconnected` o `Faulted`.
- Etiquetas con las capacidades reales reportadas por el backend (`TelemetryProvider`, `AlarmSource`, `RouterControl`, `RouterLockControl`, `TallyDisplay`).

Al hacer clic en un dispositivo, los paneles centrales de `Operations` cargan inmediatamente sus datos y se adaptan a sus capacidades.

---

## 3.5 Paneles dinámicos en `Operations`

| Panel | Cuándo se muestra | Función principal |
| :--- | :--- | :--- |
| **`ParametersPanel`** (`Telemetry Parameters`) | Equipos con telemetría / parámetros | Lista de valores actuales (texto, numérico, enumeración, unidad) y botón **`Poll Now`** para forzar lectura en `ITelemetryProvider`. |
| **`DeviceDetailPanel`** (`Device Detail & History`) | Al seleccionar un dispositivo | Dos pestañas: **`Telemetry Charts`** (gráficas `recharts` de `15m`, `1h`, `24h`) y **`Alarm History`** (últimas 100 transiciones). |
| **`RouterMatrixPanel`** (`Router Matrix Control`) | Solo si el equipo tiene `RouterControl` | Vistas **`XY Matrix`** y **`Table`**, filtros rápidos (`Filter inputs…`, `Filter outputs…`), *Take* con un clic y botones **`Lock`**/`**Unlock**` (solo si además tiene `RouterLockControl`). |
| **`SalvoPanel`** (`Routing Salvos (Macros)`) | Siempre disponible en `Operations` | Creación, edición, borrado y ejecución de salvos multi-equipo persistidos en SQLite. |
| **`TallyDisplayPanel`** (`Tally / UMD Displays`) | Solo si el equipo tiene `TallyDisplay` | Lectura (`Load`) y envío (`Send UMD`) de textos y tallies (`Off`, `Red`, `Green`, `Amber`) por `Screen` e `Index`. |
| **`AlarmConsole`** (`Alarm Console (N)`) | Siempre visible en `Operations` | Tabla de alarmas con filtros (`All`, `Active`, `Acked`, `Cleared`), casilla `Selected device only` y botón **`ACK`**. |

---

## 3.6 Vistas modales y auxiliares

- **`DeviceConfigModal`**: formulario para crear, editar y eliminar configuraciones persistentes (`DriverType`, `Host`, `Port`, `Enabled`, `ProfilePath` con selector alimentado por `/api/config/profiles` y `SettingsJson`). Detallado en el [Capítulo 4](#capítulo-4--configuración-de-equipos-y-drivers).
- **`LoginModal`** (`Sign In to BroadcastMonitor`): solicita `Username` y `Password` cuando el backend tiene `Auth:Enabled: true` y el usuario no está autenticado. El token JWT se envía en cabecera `Authorization: Bearer` y como `?access_token=` en la conexión SignalR.
- **`AuditLogPanel`** (`Audit Log`): permite filtrar por acción (`Filter action (e.g. ROUTE_TAKE)`), por usuario (`Filter actor`) y recargar con `Refresh`.

> **Permisos en UI**: aunque la vista muestre controles de operación o administración, el backend aplica las políticas RBAC (`Viewer`, `Operator`, `Admin`) en cada endpoint REST y en `/hubs/monitoring`. Si el usuario no tiene permiso suficiente, la API responde `401 Unauthorized` o `403 Forbidden`.

---

# Capítulo 4 — Configuración de Equipos y Drivers

**BroadcastMonitor** almacena las configuraciones de equipos en SQLite (tabla `DeviceConfigurations`) y gestiona su ciclo de vida **en caliente (*hot-reload*)** mediante `DeviceManagerService`, sin necesidad de reiniciar `Broadcast.Api`.

---

## 4.1 Alta persistente (`Manage`) frente a alta rápida (`+ Quick`)

| Característica | `Manage` (`DeviceConfigModal`) | `+ Quick` |
| :--- | :--- | :--- |
| Endpoints | `GET/POST/PUT/DELETE /api/config/devices` | `POST /api/devices` |
| Tabla SQLite | `DeviceConfigurations` | `devices` |
| Instancia driver real | Sí, mediante `DriverFactory` y `DeviceManagerService` | No (solo registra metadatos del equipo) |
| Autoarranque al reiniciar | Sí, si `Enabled: true` | No levanta conexión de transporte |
| *Hot-reload* al editar/borrar | Sí, detiene la instancia anterior y arranca la nueva | No aplica |

Para operar cualquier equipo real, agente SNMP o simulador externo, utiliza siempre **`Manage`**.

---

## 4.2 Ciclo de vida *hot-reload*

Al iniciar `Broadcast.Api`, `DeviceManagerService` lee de SQLite todas las filas de `DeviceConfigurations` con `Enabled = true`, solicita a `DriverFactory` la instancia del driver correspondiente, la registra en `InMemoryDeviceRegistry` (exponiendo sus capacidades reales) y llama a `StartAsync`. Al crear, actualizar o borrar una configuración desde la UI o la API REST ocurre la siguiente secuencia:

```mermaid
sequenceDiagram
    actor Admin
    participant UI as "DeviceConfigModal (React)"
    participant API as "ConfigEndpoints (/api/config/devices)"
    participant DM as "DeviceManagerService"
    participant DB as "SQLite (DeviceConfigurations)"
    participant DF as "DriverFactory"
    participant REG as "InMemoryDeviceRegistry"
    participant DRV as "IDeviceDriver"

    Admin->>UI: Guarda equipo (POST o PUT)
    UI->>API: JSON DeviceConfigurationRequest
    API->>DM: UpsertAndApplyAsync(config)
    DM->>DF: Valida y crea instancia segun DriverType
    DM->>DB: Persiste configuracion
    opt Instancia previa activa
        DM->>DRV: StopAsync() y DisposeAsync()
        DM->>REG: Unregister(id)
    end
    opt Enabled = true
        DM->>REG: Register(nuevoDriver)
        DM->>DRV: StartAsync()
    end
    DM-->>API: DeviceConfiguration guardada
    API-->>UI: 201 Created / 200 OK
```

---

## 4.3 Catálogo de los 7 `DriverType` soportados

La lista dinámica expuesta por `GET /api/config/drivers` procede de `DriverFactory`:

| `DriverType` | Puerto por defecto | Transporte | Capacidades ISP | Notas clave |
| :--- | :---: | :--- | :--- | :--- |
| **`Videohub`** | `9990` | TCP | `RouterControl`, `RouterLockControl` | Autodetección de tamaño, etiquetas, bloqueos y estados al conectar. Ventana FIFO (`MAX_IN_FLIGHT=4`, `ACK_TIMEOUT=2s`). |
| **`Swp08`** | `8910` | TCP | `RouterControl` | Pro-Bel SW-P-08 binario (`DLE STX`/`DLE ETX`, *byte stuffing* `0x10`, checksum C2 mod 256). |
| **`Nmos`** | `80` (sim `8010`) | HTTP/REST + WS | `RouterControl` | AMWA NMOS IS-04 v1.3 (Query + WebSocket) e IS-05 v1.1 (Connection Management). |
| **`TslUmd`** | `40001` | UDP o TCP | `TallyDisplay` | TSL UMD v3.1 (18 bytes fijos) y v5.0 (PBC/VER/FLAGS/SCREEN/INDEX/CONTROL/LENGTH). |
| **`SnmpGeneric`** | `161` | UDP | `TelemetryProvider`, `AlarmSource` | Requiere `ProfilePath` relativo (`.json` dentro de `profiles/`, validado contra *path traversal*). |
| **`SimulatedRouter`** | N/A | Memoria | `RouterControl`, `RouterLockControl` | Matriz virtual 8×8 de nivel `Video` (`AUX 6`, índice `7`, arranca bloqueada). |
| **`SimulatedTelemetry`** | N/A | Memoria | `TelemetryProvider`, `AlarmSource` | Parámetro `cpu_temp` oscilando entre `58–82 °C`; alarma `TEMP_HIGH` si ≥ `75 °C`. |

---

## 4.4 Campos de configuración y `SettingsJson`

Cada registro de `DeviceConfigurations` incluye:
- `Id`: identificador único (p. ej. `vh-studio-a`).
- `Name`: nombre legible mostrado en UI y sinóptico.
- `DriverType`: uno de los 7 valores exactos de la tabla anterior.
- `Host`: IP o nombre DNS (en Docker Compose, `broadcast-simulators` para el laboratorio incluido).
- `Port`: puerto TCP/UDP/HTTP.
- `Enabled`: `true` para arrancar el driver automáticamente; `false` para conservar la ficha parada.
- `ProfilePath`: obligatorio solo en `SnmpGeneric` (nombre de archivo dentro de `profiles/`, p. ej. `ups-rfc1628.json`).
- `SettingsJson`: cadena JSON opcional con parámetros específicos del driver.

### Claves `SettingsJson` exactas por driver

#### `Swp08`
| Clave | Rango | Por defecto | Descripción |
| :--- | :---: | :---: | :--- |
| `matrix` | `0..15` | `0` | Número de matriz SW-P-08. |
| `level` | `0..15` | `0` | Nivel lógico SW-P-08. |
| `inputCount` | `1..1024` | `16` | Cantidad de entradas expuestas en la matriz XY. |
| `outputCount` | `1..1024` | `16` | Cantidad de salidas expuestas en la matriz XY. |

Ejemplo para el simulador `probel-sirius-32x32.json`:
```json
{
  "matrix": 0,
  "level": 0,
  "inputCount": 32,
  "outputCount": 32
}
```

#### `Nmos`
| Clave | Rango / Valores | Por defecto | Descripción |
| :--- | :--- | :---: | :--- |
| `scheme` | `"http"` / `"https"` | `"http"` | Esquema HTTP del Registry IS-04. |
| `apiVersion` / `queryApiVersion` | texto | `"v1.3"` | Versión de Query API (`/x-nmos/query/<ver>/`). |
| `connectionApiVersion` | texto | `"v1.1"` | Versión de Connection API (`/x-nmos/connection/<ver>/`). |
| `pollIntervalSeconds` | `1..3600` | `5` | Intervalo de sondeo periódico (o *fallback* si cae WS). |
| `timeoutSeconds` | `1..120` | `5` | Timeout por petición HTTP. |
| `authorization` | texto | vacío | Cabecera `Authorization` opcional. |
| `enableWebSocket` | booleano | `true` | Activa suscripciones IS-04 v1.3 por WebSocket (`/devices`, `/senders`, `/receivers`). |

Ejemplo para el simulador `nmos-studio-ip.json`:
```json
{
  "scheme": "http",
  "queryApiVersion": "v1.3",
  "connectionApiVersion": "v1.1",
  "pollIntervalSeconds": 5,
  "timeoutSeconds": 5,
  "enableWebSocket": true
}
```

#### `TslUmd`
| Clave | Rango / Valores | Por defecto | Descripción |
| :--- | :--- | :---: | :--- |
| `version` | `"3.1"` / `"5.0"` | `"5.0"` | Versión del protocolo TSL UMD. |
| `transport` | `"udp"` / `"tcp"` | `"udp"` | Transporte de red. |
| `dleStx` | booleano | `true` en v5.0 TCP | Activa framing `DLE STX` sobre TCP. |
| `brightness` | `0..3` | `3` | Brillo de los indicadores tally. |
| `localPort` | `0..65535` | `0` | Puerto local de escucha opcional (UDP). |

Ejemplo:
```json
{
  "version": "5.0",
  "transport": "tcp",
  "dleStx": true,
  "brightness": 3
}
```

#### `SnmpGeneric`
| Clave | Por defecto | Descripción |
| :--- | :---: | :--- |
| `community` | `"public"` | Comunidad SNMP v1/v2c. |

Ejemplo (combinado con `ProfilePath: "ups-rfc1628.json"` y `Port: 161`):
```json
{
  "community": "public"
}
```

> **Equipos simulados en Docker**: si levantas `docker compose --profile simulators up -d --build`, los cuatro dispositivos de `simulators/studio-a.json` quedan accesibles con `Host: "broadcast-simulators"` en los puertos `9990` (`Videohub`), `8910` (`Swp08`), `40001` (`TslUmd`) y `8010` (`Nmos`).

---

# Capítulo 5 — Matriz XY, Lock/Unlock, Salvos y Tally/UMD

Este capítulo describe los controles operativos en tiempo real para matrices (`RouterControl`), bloqueos de salida (`RouterLockControl`), macros multi-crosspoint (`SalvoPanel`) y pantallas de señalización Tally/UMD (`TallyDisplay`).

---

## 5.1 Panel de matriz (`RouterMatrixPanel`)

Cuando seleccionas un equipo con capacidad `RouterControl` (`Videohub`, `Swp08`, `Nmos` o `SimulatedRouter`), el panel **`Router Matrix Control`** se activa automáticamente con dos modos de trabajo:

- **`XY Matrix`**: cuadrícula interactiva de entradas frente a salidas usando las etiquetas reales del equipo (`INPUT LABELS`/`OUTPUT LABELS` en Videohub, `label` de *senders*/*receivers* en NMOS o numeración configurada en SW-P-08). La intersección activa se muestra resaltada y un clic ejecuta el **Take** inmediato.
- **`Table`**: listado tabular compacto de salidas con su origen actual, útil para pantallas pequeñas o matrices grandes.

Controles disponibles:
- Filtros rápidos **`Filter inputs…`** y **`Filter outputs…`** con botón **`Clear`**.
- Selector de nivel (`Video`, `Monitoring`, `Serial`, `Audio`, `Data`, `Mux` según los niveles expuestos por el equipo).
- Botones **`Lock`** y **`Unlock`** por salida cuando el driver implementa **`RouterLockControl`** (`Videohub` y `SimulatedRouter`).

---

## 5.2 Flujo de una conmutación `Take`

### Flujo genérico (Videohub / SW-P-08 / SimulatedRouter)

```mermaid
sequenceDiagram
    actor Op as "Operador"
    participant UI as "RouterMatrixPanel (React)"
    participant API as "MonitoringEndpoints (/take)"
    participant DRV as "IRouterControl (Driver)"
    participant COD as "Codec + ITransport"
    participant HW as "Matriz Broadcast"
    participant BUS as "IEventBus + SignalR"

    Op->>UI: Clic en cruce (salida D, entrada S)
    UI->>API: POST /api/devices/{id}/take
    API->>DRV: RouteAsync(D, S, level)
    DRV->>COD: Codifica comando (ASCII / SW-P-08)
    COD->>HW: Envia trama por TCP
    HW-->>COD: ACK / Tally actualizado
    COD-->>DRV: Mensaje decodificado
    DRV->>BUS: CrosspointChangedEvent
    BUS-->>UI: SignalR CrosspointChanged
    API-->>UI: 200 OK (Crosspoint)
```

Detalles específicos por protocolo:
- **Blackmagic Videohub**: aplica control de flujo FIFO con `MAX_IN_FLIGHT = 4` y `ACK_TIMEOUT = 2 s`. Si la salida está bloqueada por el propio equipo u otro controlador, la API devuelve `409 Conflict` y el registro queda en `AuditLogs` con `succeeded = false`.
- **Pro-Bel SW-P-08**: encapsula cada comando entre `DLE STX` (`0x10 0x02`) y `DLE ETX` (`0x10 0x03`), escapando bytes `0x10` como `0x10 0x10` (*byte stuffing*) y añadiendo `BYTE_COUNT` y `CHECKSUM` en complemento a dos módulo 256.

### Flujo específico AMWA NMOS (IS-04 v1.3 + IS-05 v1.1)

En NMOS las entradas representan **Senders** y las salidas representan **Receivers**. Al ejecutar `TakeAsync`, `NmosRouterDriver` realiza la negociación HTTP/SDP contra el nodo propietario del *receiver*:

```mermaid
sequenceDiagram
    actor Op as "Operador"
    participant API as "MonitoringEndpoints (/take)"
    participant DRV as "NmosRouterDriver"
    participant REG as "Query API IS-04 (v1.3)"
    participant RX as "Connection API IS-05 (v1.1)"
    participant BUS as "IEventBus + SignalR"

    Op->>API: POST /api/devices/{id}/take
    API->>DRV: RouteAsync(destIdx, srcIdx, level)
    DRV->>REG: Consulta sender y receiver en cache
    DRV->>RX: GET manifest_href del sender (fallback /transportfile)
    RX-->>DRV: Archivo SDP (SMPTE ST 2110)
    DRV->>RX: PATCH /single/receivers/{id}/staged (activate_immediate)
    RX-->>DRV: 200 OK (estado staged/active)
    DRV->>BUS: CrosspointChangedEvent
    BUS-->>API: Actualizacion en tiempo real
    API-->>Op: 200 OK (Crosspoint)
```

Si la petición HTTP o la activación falla, el driver publica la alarma **`NMOS_ROUTE_FAILED`**. Adicionalmente, con `enableWebSocket: true`, el driver se suscribe a *grains* WebSocket de IS-04 v1.3 (`/devices`, `/senders`, `/receivers`) y emite `RouterInventoryChanged` cuando aparecen o desaparecen flujos; si WebSocket no está disponible, conmuta automáticamente al sondeo periódico (`pollIntervalSeconds`).

Para desconectar un *receiver* NMOS existe el comando **`disconnect`** vía `POST /api/devices/{id}/commands` con `action: "disconnect"`.

---

## 5.3 Bloqueo y desbloqueo de salidas (`IRouterLockControl`)

Los equipos que implementan `IRouterLockControl` (`Videohub` y `SimulatedRouter`) exponen los botones **`Lock`** y **`Unlock`** directamente en `RouterMatrixPanel` y dos endpoints REST (política `Operator`):

```http
POST /api/devices/{deviceId}/outputs/{destinationIndex}/lock
Content-Type: application/json

{ "level": "Video" }
```

```http
POST /api/devices/{deviceId}/outputs/{destinationIndex}/unlock
Content-Type: application/json

{ "level": "Video", "forceUnlock": false }
```

En `SimulatedRouter`, la salida **AUX 6** (índice `7`) arranca bloqueada por defecto para permitir probar la protección contra conmutaciones accidentales (`409 Conflict`).

---

## 5.4 Salvos y macros multi-equipo (`SalvoPanel`)

Un **Salvo** (`RoutingSalvo`) agrupa una o varias entradas `(DeviceId, DestinationIndex, SourceIndex, Level)` que se ejecutan en secuencia sobre una o múltiples matrices (incluso combinando Videohub, SW-P-08 y NMOS en la misma macro). Los salvos se persisten en la tabla SQLite `Salvos`.

Flujo de trabajo en **`Routing Salvos (Macros)`**:
1. Crea o edita un salvo (`+ Add Route` para añadir cruces manualmente o **`Add current selected routes`** para capturar rutas actuales).
2. Guarda con **`Save Salvo`** (requiere rol `Admin`).
3. Ejecuta con **`Execute`** (requiere rol `Operator`).

La respuesta `SalvoExecutionResult` de `POST /api/salvos/{salvoId}/execute` informa con precisión si todas las rutas tuvieron éxito (`AllSucceeded`), cuántas pasaron (`SucceededCount`), cuántas fallaron (`FailedCount`) y el detalle individual por entrada (reporte de fallo parcial).

---

## 5.5 Control de Tally / UMD (`TallyDisplayPanel`)

Al seleccionar un dispositivo con capacidad **`TallyDisplay`** (`TslUmd`), se habilita el panel **`Tally / UMD Displays`**:

- **`Load`**: consulta el estado actual de displays (`GET /api/devices/{deviceId}/tallies`).
- **`Screen`** e **`Index`**: identifican el monitor/pantalla y la dirección UMD destino.
- **`UMD Text`**: texto del rótulo (en TSL **v3.1** se trunca/rellena de forma segura a **16 caracteres ASCII**; en **v5.0** admite longitud variable).
- **`Left Tally`**, **`Right Tally`** y **`Text Tally`**: seleccionables entre `Off`, `Red`, `Green` y `Amber`.
- **`Send UMD`**: envía la trama (`POST /api/devices/{deviceId}/tallies`, política `Operator`) y sincroniza el estado en tiempo real con el resto de clientes conectados mediante el evento SignalR **`TallyChanged`**.

Ejemplo de petición directa a la API:

```http
POST /api/devices/tsl-mv-v5/tallies
Content-Type: application/json

{
  "screen": 0,
  "index": 1,
  "text": "CAM 1 PGM",
  "leftTally": "Red",
  "rightTally": "Off",
  "textTally": "Green"
}
```

---

# Capítulo 6 — Sinópticos y Flujo de Señal

La pestaña **`Signal Flow`** (`TopologyView.tsx`) ofrece un editor interactivo de sinópticos construido con **`@xyflow/react`** en modo oscuro (`forceColorMode="dark"`), equipado con controles de zoom/encuadre (`Controls`) y minimapa (`MiniMap`). Cada equipo registrado aparece como un nodo arrastrable cuyo borde y estado de salud cambian en vivo según los eventos recibidos por SignalR.

---

## 6.1 Ejemplo visual de sinóptico de estudio (`Studio A MCR Lab`)

El siguiente diagrama refleja los 4 equipos del escenario `simulators/studio-a.json` junto con un nodo de monitorización SNMP de infraestructura:

```mermaid
flowchart LR
    VH["vh-40x40 (Videohub 40x40 SDI)"]
    SWP["swp-32x32 (Pro-Bel Sirius 32x32)"]
    NMOS["nmos-ip (NMOS ST 2110 8x8)"]
    TSL["tsl-mv-v5 (TSL UMD v5 Multiviewer)"]
    UPS["ups-mcr (SNMP UPS RFC 1628)"]

    VH -- "Tie Lines SDI" --> SWP
    SWP -- "SDI to IP Gateway" --> NMOS
    NMOS -- "Multiviewer Feeds" --> TSL
    VH -- "Tally Metadata" --> TSL
    UPS -. "Power Supervision (SNMP)" .-> VH
```

---

## 6.2 Semáforo de salud en tiempo real (`computeHealth`)

La leyenda **`Connected` / `Warning` / `Critical / Disconnected`** refleja exactamente las reglas de `computeHealth` evaluadas en el cliente a partir de `ConnectionState` y la lista de alarmas activas o reconocidas del dispositivo:

| Color / Estado | Condición exacta |
| :--- | :--- |
| **Rojo (`critical`)** | El equipo está en `Disconnected` o `Faulted`, **o** tiene al menos una alarma en estado `Active` con severidad `Critical`. |
| **Ámbar (`warning`)** | No cumple la condición roja, y está en `Connecting` / `Reconnecting`, **o** tiene alarmas `Warning` (`Active` o `Acked`), **o** tiene alarmas `Critical` ya reconocidas (`Acked`). |
| **Verde (`connected`)** | El equipo está `Connected` y no tiene alarmas `Active` ni `Acked` de severidad `Warning` o `Critical`. |

---

## 6.3 Operaciones del editor `Signal Flow Topology`

| Acción / Botón | Qué hace |
| :--- | :--- |
| **Arrastrar nodo** | Reposiciona el equipo en el lienzo (coordenadas `x`, `y`). |
| **Arrastrar conector derecho → izquierdo** | Crea un enlace de flujo de señal entre dos equipos. |
| **Doble clic en nodo o `Inspect Device`** | Selecciona el equipo y salta directamente a la vista `Operations`. |
| **`Remove Selected Link`** (o `Backspace`/`Delete`) | Elimina la conexión seleccionada. |
| **`Auto Arrange`** | Recoloca automáticamente los nodos en una cuadrícula ordenada. |
| **`Save Layout`** | Persiste nodos y enlaces en SQLite mediante `PUT /api/topology` (requiere rol `Admin`). |

---

## 6.4 Persistencia REST (`GET/PUT /api/topology`)

La disposición se guarda en la tabla SQLite `TopologyLayouts` como documento JSON validado en el servidor:

- Todos los nodos deben tener `DeviceId` no vacío y coordenadas numéricas **finitas** (`double.IsFinite(X)` y `double.IsFinite(Y)`).
- Todos los enlaces deben incluir `Id`, `SourceDeviceId` y `TargetDeviceId` no vacíos.
- Cada guardado correcto genera una entrada `TOPOLOGY_SAVE` en `AuditLogs` con el recuento de nodos y enlaces.

Ejemplo de payload `PUT /api/topology`:

```json
{
  "nodes": [
    { "deviceId": "vh-40x40", "x": 100, "y": 140 },
    { "deviceId": "swp-32x32", "x": 420, "y": 140 },
    { "deviceId": "nmos-ip", "x": 740, "y": 140 },
    { "deviceId": "tsl-mv-v5", "x": 740, "y": 340 }
  ],
  "edges": [
    {
      "id": "e-vh-swp",
      "sourceDeviceId": "vh-40x40",
      "targetDeviceId": "swp-32x32",
      "label": "Tie Lines SDI"
    }
  ]
}
```

---

# Capítulo 7 — Alarmas, Telemetría e Históricos

**BroadcastMonitor** combina supervisión inmediata en memoria (publicada al instante vía SignalR) con persistencia histórica en lote sobre SQLite para gráficas de tendencia y trazabilidad de alarmas.

---

## 7.1 Ciclo de vida de una alarma

Toda alarma utiliza las severidades canónicas **`Ok`**, **`Warning`**, **`Critical`** y **`Unknown`**, y transita por los estados **`Active`**, **`Acked`** y **`Cleared`**:

```mermaid
stateDiagram-v2
    [*] --> Active: AlarmRaisedEvent (fallo / umbral)
    Active --> Acked: POST /api/alarms/{id}/ack (Operador)
    Active --> Cleared: AlarmClearedEvent (recuperacion automatica)
    Acked --> Cleared: AlarmClearedEvent (condicion resuelta)
    Cleared --> [*]
```

- Cuando el operador pulsa **`ACK`**, `MonitoringEndpoints` delega primero en el `IAlarmSource` del driver propietario (si está activo) o actualiza directamente la tabla `alarms`, publica `AlarmAcknowledgedEvent` en `IEventBus`, emite `AlarmAcknowledged` por SignalR y deja registro `ALARM_ACK` en `AuditLogs`.
- Cuando la condición desaparece (p. ej. el socket se reconecta o la métrica SNMP vuelve a rango), el driver emite `AlarmClearedEvent` y la alarma pasa a **`Cleared`**.

---

## 7.2 Consola de alarmas (`AlarmConsole`)

El panel **`Alarm Console (N)`** de la vista `Operations` ofrece:
- **Filtros por estado**: `All`, `Active`, `Acked` y `Cleared`.
- **Filtro por equipo**: casilla **`Selected device only`** para aislar el dispositivo seleccionado.
- **Botón `ACK`**: disponible en alarmas en estado `Active` (requiere rol `Operator` cuando `Auth:Enabled` es `true`).

### Alarmas automáticas generadas por los drivers

| Código | Origen | Severidad | Cuándo se activa |
| :--- | :--- | :--- | :--- |
| **`CONNECTION_LOST`** | `Videohub`, `Swp08`, `TslUmd`, `Nmos` | `Critical` | Pérdida de conexión o error sostenido al contactar con el equipo o Registry IS-04. Se limpia automáticamente al recuperar la conexión. |
| **`NMOS_ROUTE_FAILED`** | `Nmos` | `Warning` / `Critical` | Error al descargar el SDP o aplicar `PATCH /staged` en IS-05. |
| **`TEMP_HIGH`** | `SimulatedTelemetry` | `Warning` | Cuando `cpu_temp` alcanza o supera `75 °C`. |
| **Reglas `alarmRule`** | `SnmpGeneric` | Según perfil JSON | Cuando una métrica SNMP cumple la condición configurada en `profiles/*.json` (véase [Capítulo 8](#capítulo-8--perfiles-snmp-declarativos)). |

---

## 7.3 Gráficas de telemetría e histórico (`DeviceDetailPanel`)

El panel **`Device Detail & History`** contiene dos pestañas:

1. **`Telemetry Charts`**:
   - Representa gráficas de línea interactivas con **`recharts`** para los parámetros numéricos del equipo seleccionado.
   - Selectores de rango temporal: **`15m`**, **`1h`** y **`24h`** (`GET /api/devices/{id}/history?parameterId=...&from=...&to=...`).
   - Muestra el valor actual, mínimo y máximo del periodo y añade en tiempo real las nuevas muestras numéricas que llegan por SignalR (`ParameterChanged`).

2. **`Alarm History`**:
   - Muestra las últimas **100** transiciones históricas del equipo consultando `GET /api/alarms/history?deviceId=...&limit=100` (el endpoint acepta un máximo de `1000`).

---

## 7.4 Grabación en lote y política de retención

Para evitar que ráfagas de telemetría bloqueen el flujo en tiempo real, `Broadcast.Infrastructure` separa el camino caliente (`IEventBus` → SignalR) del almacenamiento en SQLite:

- **`TelemetryRecorderService`**: se suscribe al `IEventBus` mediante un canal acotado con política `DropOldest` y persiste lotes en las tablas `TelemetrySamples` y `AlarmHistory`.
- **`RetentionCleanupService`**: se ejecuta periódicamente y purga registros antiguos de **`TelemetrySamples`**, **`AlarmHistory`** y **`AuditLogs`**.

Valores por defecto configurables en `src/Broadcast.Api/appsettings.json`:

| Clave | Valor por defecto | Función |
| :--- | :---: | :--- |
| `TelemetryRecorder:MaxBatchSize` | `50` | Máximo de registros por escritura en lote. |
| `TelemetryRecorder:FlushInterval` | `"00:00:01"` | Tiempo máximo antes de volcar el lote pendiente. |
| `TelemetryRecorder:BufferCapacity` | `4096` | Capacidad de cola interna antes de descartar los elementos más antiguos. |
| `Retention:Days` | `30` | Antigüedad máxima conservada antes de purgar. |
| `Retention:CleanupInterval` | `"01:00:00"` | Frecuencia de ejecución del servicio de limpieza. |

---

# Capítulo 8 — Perfiles SNMP Declarativos

Por regla estricta de arquitectura (`AGENTS.md`), **BroadcastMonitor prohíbe escribir OIDs SNMP literales en código C#**. Todo equipo SNMP (tablas, métricas, unidades, enumeraciones y reglas de alarma) se describe mediante archivos JSON declarativos dentro de la carpeta **`profiles/`**.

---

## 8.1 Pipeline de monitorización SNMP

```mermaid
flowchart LR
    JSON["profiles/*.json (Definicion declarativa)"]
    PAR["SnmpProfileParser (Validacion de esquema)"]
    SCH["PollingScheduler (PeriodicTimer)"]
    TR["SnmpTransport (SharpSnmpLib v1/v2c GET/WALK)"]
    MAP["SnmpProfileMapper (Escala, offset, enumMap, alarmRule)"]
    BUS["IEventBus (ParameterChanged / AlarmRaised / AlarmCleared)"]

    JSON --> PAR
    PAR --> SCH
    SCH --> TR
    TR --> MAP
    MAP --> BUS
```

---

## 8.2 Esquema JSON actual (`metrics`)

El esquema estándar validado por `SnmpProfileParser` utiliza:

- Cabecera: `profileId`, `name`, `vendor`, `deviceType`, `version` (`v1` o `v2c`), `defaultPort` (`161`), `pollIntervalSeconds`.
- Lista **`metrics`**, donde cada elemento admite:
  - `id`, `name`, `oid`: identificador único, nombre legible y OID numérico.
  - `mode`: **`get`** (valor escalar) o **`walk`** (subárbol/tabla SNMP).
  - `dataType`: **`string`**, **`integer`**, **`double`**, **`boolean`**, **`timeTicks`** o **`enum`**.
  - `scale` y `offset` (opcionales): transformación lineal `valor * scale + offset`.
  - `unit` (opcional): unidad mostrada en UI y gráficas (`°C`, `%`, `s`, `RPM`, `MB`, etc.).
  - `enumMap` (opcional): diccionario que traduce códigos enteros a etiquetas legibles (p. ej. `"1": "OK", "2": "Warning", "3": "Fault"`).
  - `alarmRule` (opcional): evaluación automática con `condition`, `threshold`, `severity`, `code` y `message`.

### Condiciones `alarmRule` soportadas

| Valor de `condition` | Evaluación |
| :--- | :--- |
| `equals` | Igual al umbral (`threshold`). |
| `notEquals` | Distinto al umbral. |
| `greaterThan` | Estrictamente mayor que el umbral. |
| `lessThan` | Estrictamente menor que el umbral. |
| `greaterThanOrEqual` | Mayor o igual al umbral. |
| `lessThanOrEqual` | Menor o igual al umbral. |

> **Compatibilidad legada**: `SnmpProfileParser` sigue aceptando el formato anterior basado en arrays separados `parameters` (con `valueMap`) y `alarms`, como el que utiliza `profiles/generic-mib2.json`. Para perfiles nuevos se recomienda siempre el formato `metrics`.

---

## 8.3 Catálogo de los 5 perfiles incluidos en `profiles/`

| Archivo | Estándar / Origen | `pollIntervalSeconds` | Métricas principales | Alarmas automáticas |
| :--- | :--- | :---: | :--- | :--- |
| **`generic-mib2.json`** | IETF RFC 1213 (MIB-II, formato legado `parameters`/`alarms`) | `5 s` (`5000 ms`) | `sysDescr`, `sysUpTime`, `sysName`, `ifNumber`, `ifOperStatus1` | `NO_INTERFACES` (`ifNumber == 0`) |
| **`windows-lhm.json`** | Ejemplo LibreHardwareMonitor (PEN RFC 5612 `32473`) | `5 s` | `cpu_temp` (`0.1 °C`), `cpu_load` (`%`), `psu_health` (`enum`), `fan_rpm` (`walk`, `RPM`) | `CPU_TEMP_HIGH` (`> 75`), `CPU_LOAD_CRITICAL` (`>= 95`), `PSU_FAULT` (`== 3`), `FAN_RPM_LOW` (`< 500`) |
| **`ups-rfc1628.json`** | IETF RFC 1628 (`UPS-MIB`) | `10 s` | `ups_battery_status` (`enum`), `ups_charge_remaining` (`%`), `ups_battery_temp` (`°C`), `ups_output_source` (`enum`), `ups_alarms_present` | `UPS_BATTERY_LOW` (`>= 3`), `UPS_CHARGE_LOW` (`< 30`), `UPS_TEMP_HIGH` (`> 45`), `UPS_ON_BATTERY` (`== 5`), `UPS_ACTIVE_ALARM` (`> 0`) |
| **`switch-ifmib.json`** | IETF RFC 2863 (`IF-MIB`) | `10 s` | `sys_name`, `sys_uptime` (`0.01 s`), `if_number`, `if_oper_status` (`walk`), `if_in_errors` (`walk`), `if_out_errors` (`walk`) | `PORT_LINK_DOWN` (`== 2`), `PORT_IN_ERRORS` (`> 0`), `PORT_OUT_ERRORS` (`> 0`) |
| **`host-resources-rfc2790.json`** | IETF RFC 2790 (`HOST-RESOURCES-MIB`) | `10 s` | `hr_system_uptime` (`0.01 s`), `hr_system_processes`, `hr_memory_size_mb` (`MB`), `hr_processor_load` (`walk`, `%`) | `CPU_CORE_HIGH` (`>= 90`) |

---

## 8.4 Ejemplo real (`profiles/ups-rfc1628.json`, fragmento)

```json
{
  "profileId": "ups-rfc1628",
  "name": "Standard UPS (RFC 1628 UPS-MIB)",
  "vendor": "IETF Standard",
  "deviceType": "Ups",
  "version": "v2c",
  "defaultPort": 161,
  "pollIntervalSeconds": 10,
  "metrics": [
    {
      "id": "ups_battery_status",
      "name": "Battery Status",
      "oid": "1.3.6.1.2.1.33.1.2.1.0",
      "mode": "get",
      "dataType": "enum",
      "enumMap": {
        "1": "unknown",
        "2": "batteryNormal",
        "3": "batteryLow",
        "4": "batteryDepleted"
      },
      "alarmRule": {
        "condition": "greaterThanOrEqual",
        "threshold": "3",
        "severity": "critical",
        "code": "UPS_BATTERY_LOW",
        "message": "UPS battery status is low or depleted."
      }
    }
  ]
}
```

---

## 8.5 Cómo crear y cargar un perfil nuevo

1. Crea un archivo `.json` en `profiles/` (por ejemplo `profiles/mi-equipo.json`) siguiendo el esquema `metrics` mostrado arriba.
2. Verifica que la API lo detecta sin reiniciar (en Docker, `./profiles:/app/profiles:ro` ya está montado como volumen):
   ```bash
   curl http://localhost:5000/api/config/profiles
   ```
3. Selecciona **`SnmpGeneric`** en **`Manage`** (`DeviceConfigModal`), elige el nuevo perfil en el desplegable **`ProfilePath`** e indica `{"community":"public"}` (o la comunidad de solo lectura de tu equipo) en `SettingsJson`.
4. Si deseas validar automáticamente el perfil dentro de la suite de pruebas, ejecuta:
   ```bash
   dotnet test --filter SnmpProfileTests
   ```
   El test `AllBuiltInProfiles_ParseRoundTripAndEvaluateStandardRfcAlarms` verifica todos los perfiles JSON incluidos en `profiles/`.

> **Seguridad de rutas**: `SnmpProfileLoader` valida que `ProfilePath` sea un nombre relativo `.json` dentro del directorio `profiles/` configurado, bloqueando intentos de *path traversal* (`..`).

---

# Capítulo 9 — Seguridad, Simuladores, Mantenimiento y Anexos

---

## 9.1 Seguridad, RBAC y Auditoría (`Auth:Enabled`)

Por defecto (`Auth:Enabled: false`), la API opera en modo laboratorio abierto tratando las peticiones como `anonymous` con rol `Admin`. En entornos compartidos o de producción, activa la autenticación en `appsettings.json` o mediante variables de entorno:

```json
{
  "Auth": {
    "Enabled": true,
    "SigningKey": "clave-secreta-larga-de-al-menos-32-caracteres",
    "TokenLifetimeMinutes": 480,
    "Users": [
      { "Username": "admin", "Password": "cambia-esta-password", "Role": "Admin" },
      { "Username": "operador", "Password": "cambia-esta-password", "Role": "Operator" },
      { "Username": "supervisor", "Password": "cambia-esta-password", "Role": "Viewer" }
    ],
    "ApiKeys": [
      { "Name": "automation-bot", "Key": "bm-api-key-secreta", "Role": "Operator" }
    ]
  }
}
```

### Flujo de autenticación, autorización y auditoría

```mermaid
flowchart TD
    REQ["Peticion HTTP o WebSocket SignalR"]
    EN{"Auth:Enabled == true?"}
    DEV["Usuario anonymous (Admin)"]
    CRED["BroadcastAuthHandler (Bearer JWT / ?access_token= / X-Api-Key)"]
    VAL{"Token o API Key valido?"}
    U401["401 Unauthorized"]
    POL{"Politica RBAC (Viewer / Operator / Admin)"}
    U403["403 Forbidden"]
    EXEC["Ejecuta endpoint / MonitoringHub"]
    AUD["Escribe AuditLogEntry en SQLite (AuditLogs)"]

    REQ --> EN
    EN -- "No" --> DEV --> EXEC
    EN -- "Si" --> CRED --> VAL
    VAL -- "No" --> U401
    VAL -- "Si" --> POL
    POL -- "Denegado" --> U403
    POL -- "Permitido" --> EXEC
    EXEC --> AUD
```

- **JWT HS256 sin dependencias NuGet externas**: implementado con BCL en `JwtTokenService`.
- **SignalR**: los clientes WebSocket envían el token en el query string `?access_token=<jwt>`.
- **Automatización M2M**: las integraciones externas pueden usar la cabecera `X-Api-Key`.
- **Auditoría (`AuditLogPanel`)**: la pestaña **`Audit Log`** muestra quién ejecutó cada acción (`ROUTE_TAKE`, `OUTPUT_LOCK`, `OUTPUT_UNLOCK`, `SALVO_UPSERT`, `SALVO_DELETE`, `SALVO_EXECUTE`, `TALLY_SEND`, `COMMAND_EXECUTE`, `ALARM_ACK`, `TOPOLOGY_SAVE`, `CONFIG_UPSERT`, `CONFIG_DELETE`, `DEVICE_UPSERT`, `DEVICE_DELETE`, `AUTH_LOGIN`), con filtros por acción y actor (`GET /api/audit`).

---

## 9.2 Laboratorio de simuladores (`tools/Broadcast.Simulators`)

La solución incluye un proyecto de consola independiente que emula equipos broadcast reales sin hardware físico:

### Formas de arranque

```bash
# Escenario completo Studio A (4 equipos simultáneos: 9990, 8910, 40001, 8010)
dotnet run --project tools/Broadcast.Simulators -- --scenario simulators/studio-a.json

# Perfil JSON individual (p. ej. modo caos Videohub)
dotnet run --project tools/Broadcast.Simulators -- --profile simulators/bmd-videohub-chaos.json

# Preset integrado
dotnet run --project tools/Broadcast.Simulators -- --preset videohub-40x40
```

| Flag CLI | Propósito |
| :--- | :--- |
| `--scenario <ruta>` | Carga un escenario JSON multi-dispositivo (p. ej. `simulators/studio-a.json`). |
| `--profile <ruta>` | Carga un perfil JSON individual (`bmd-videohub-40x40.json`, `bmd-videohub-chaos.json`, `probel-sirius-32x32.json`, `tsl-multiviewer-v5.json`, `nmos-studio-ip.json`). |
| `--preset <nombre>` | `videohub-40x40`, `swp08-32x32`, `tsl-v5-multiviewer`, `nmos-st2110`. |
| `--protocol <tipo>` | `videohub`, `swp08`, `tslumd` o `nmos`. |
| `--port <num>` | Sobrescribe el puerto de escucha. |
| `--inputs <n>` / `--outputs <n>` | Sobrescribe el tamaño de la matriz simulada. |
| `--version <ver>` | Versión del protocolo (p. ej. `3.1` / `5.0` en TSL UMD). |
| `--transport <tcp\|udp>` | Transporte para TSL UMD. |
| `--bind <ip>` | Interfaz de red de escucha (también configurable vía `SIMULATOR_BIND_ADDRESS`, p. ej. `0.0.0.0` en Docker). |

### Teclas interactivas en consola

| Tecla | Acción |
| :---: | :--- |
| `[D]` | Corta / desconecta el servidor (simula caída de red). |
| `[R]` | Restaura la escucha del servidor (prueba reconexión automática). |
| `[F]` | Simula un fallo o inyección de error. |
| `[L]` | Alterna bloqueo (*lock*) de salida. |
| `[T]` | Genera tráfico / cambio de crosspoint o tally simulado. |
| `[A]` | Dispara/alterna una condición de alarma. |
| `[S]` | Muestra el estado actual en consola. |
| `[Q]` | Detiene el simulador y sale. |

---

## Anexo A — Referencia completa de endpoints REST

### Autenticación (`AuthEndpoints`) y Salud

| Método | Ruta | Política RBAC | Descripción |
| :--- | :--- | :---: | :--- |
| `GET` | `/api/health` | Anónimo | Estado de salud (`status: "ok"`, `timestamp`). |
| `POST` | `/api/auth/login` | Anónimo | Valida `Username`/`Password` y devuelve JWT HS256. |
| `GET` | `/api/auth/me` | Anónimo | Devuelve estado de autenticación, usuario y rol actual. |

### Monitorización y control (`MonitoringEndpoints`)

| Método | Ruta | Política RBAC | Descripción |
| :--- | :--- | :---: | :--- |
| `GET` | `/api/devices` | `Viewer` | Lista todos los equipos (SQLite + activos) con estado y capacidades. |
| `GET` | `/api/devices/{deviceId}` | `Viewer` | Resumen de un equipo concreto. |
| `POST` | `/api/devices` | `Admin` | Alta/actualización rápida en tabla `devices`. |
| `DELETE` | `/api/devices/{deviceId}` | `Admin` | Elimina un equipo de `devices` y del registro activo. |
| `GET` | `/api/devices/{deviceId}/parameters` | `Viewer` | Snapshot de parámetros (`?refresh=true` sondea `ITelemetryProvider`). |
| `GET` | `/api/devices/{deviceId}/history` | `Viewer` | Histórico numérico (`?parameterId=...&from=...&to=...`). |
| `GET` | `/api/devices/{deviceId}/ports` | `Viewer` | Entradas y salidas de un equipo `IRouterControl`. |
| `GET` | `/api/devices/{deviceId}/crosspoints` | `Viewer` | Estado actual de crosspoints. |
| `POST` | `/api/devices/{deviceId}/crosspoints/route` | `Operator` | Ejecuta conmutación `Take` (`destinationIndex`, `sourceIndex`, `level`). |
| `POST` | `/api/devices/{deviceId}/take` | `Operator` | Alias de `/crosspoints/route`. |
| `POST` | `/api/devices/{deviceId}/outputs/{destinationIndex}/lock` | `Operator` | Bloquea una salida (`IRouterLockControl`). |
| `POST` | `/api/devices/{deviceId}/outputs/{destinationIndex}/unlock` | `Operator` | Desbloquea una salida (`forceUnlock` opcional). |
| `GET` | `/api/devices/{deviceId}/tallies` | `Viewer` | Lista displays actuales (`ITallyDisplay`). |
| `POST` | `/api/devices/{deviceId}/tallies` | `Operator` | Envía actualización UMD (`screen`, `index`, `text`, `leftTally`, `rightTally`, `textTally`). |
| `POST` | `/api/devices/{deviceId}/commands` | `Operator` | Envía comando genérico al driver (p. ej. `disconnect` en NMOS). |
| `GET` | `/api/alarms` | `Viewer` | Lista alarmas filtrables por `?deviceId=...&state=...`. |
| `GET` | `/api/alarms/history` | `Viewer` | Histórico de transiciones (`?deviceId=...&limit=100`, máx. `1000`). |
| `POST` | `/api/alarms/{alarmId}/acknowledge` | `Operator` | Reconoce una alarma (`ACK`). |
| `POST` | `/api/alarms/{alarmId}/ack` | `Operator` | Alias de `/acknowledge`. |
| `GET` | `/api/topology` | `Viewer` | Obtiene la topología guardada (`nodes`, `edges`). |
| `PUT` | `/api/topology` | `Admin` | Guarda posiciones y enlaces en SQLite. |
| `GET` | `/api/salvos` | `Viewer` | Lista salvos configurados. |
| `POST` | `/api/salvos` | `Admin` | Crea un salvo. |
| `PUT` | `/api/salvos/{salvoId}` | `Admin` | Actualiza un salvo existente. |
| `DELETE` | `/api/salvos/{salvoId}` | `Admin` | Elimina un salvo. |
| `POST` | `/api/salvos/{salvoId}/execute` | `Operator` | Ejecuta todas las rutas de un salvo devolviendo `SalvoExecutionResult`. |
| `GET` | `/api/audit` | `Viewer` | Consulta `AuditLogs` (`?action=...&actor=...&limit=100`, máx. `1000`). |

### Configuración dinámica (`ConfigEndpoints`)

| Método | Ruta | Política RBAC | Descripción |
| :--- | :--- | :---: | :--- |
| `GET` | `/api/config/devices` | `Viewer` | Lista todas las configuraciones persistentes (`DeviceConfigurations`). |
| `POST` | `/api/config/devices` | `Admin` | Crea y aplica en caliente una configuración. |
| `PUT` | `/api/config/devices/{id}` | `Admin` | Actualiza y reinicia en caliente un equipo. |
| `DELETE` | `/api/config/devices/{id}` | `Admin` | Detiene el driver y borra la configuración. |
| `GET` | `/api/config/profiles` | `Viewer` | Lista los perfiles SNMP `.json` válidos en `profiles/`. |
| `GET` | `/api/config/drivers` | `Viewer` | Lista los 7 `DriverType` registrados en `DriverFactory`. |

---

## Anexo B — Eventos SignalR (`/hubs/monitoring`)

Cuando `Auth:Enabled` es `true`, el hub requiere política **`Viewer`**. Los 8 eventos retransmitidos en tiempo real a los clientes suscritos son:

1. `ParameterChanged` — actualización de un parámetro o métrica de telemetría.
2. `AlarmRaised` — nueva alarma `Active`.
3. `AlarmCleared` — alarma resuelta (`Cleared`).
4. `AlarmAcknowledged` — alarma reconocida por un operador (`Acked`).
5. `CrosspointChanged` — cambio de cruce en una matriz.
6. `RouterInventoryChanged` — alta/baja/cambio de etiquetas en inventario dinámico (p. ej. NMOS).
7. `ConnectionStateChanged` — transición de `ConnectionState`.
8. `TallyChanged` — actualización de texto o estado de color UMD/Tally.

---

## Anexo C — CI/CD, SQLite, Backups y Diagnóstico

### Integración continua (`.github/workflows/ci.yml`)

El flujo de GitHub Actions ejecuta dos jobs automáticos:
1. **`build-and-test`**: compila la solución .NET 10 en `Release`, ejecuta **`dotnet test`** (130 pruebas xUnit) y compila `web/` con Node 22 (`npm ci` + `npm run build`).
2. **`docker-build`**: verifica la compilación de los dos `Dockerfile` (aplicación principal y `tools/Broadcast.Simulators/Dockerfile`).

### Tablas de la base de datos SQLite (8 tablas)

| Tabla | Contenido |
| :--- | :--- |
| `DeviceConfigurations` | Configuraciones de drivers gestionadas por `DeviceManagerService`. |
| `devices` | Ficha persistida de equipos conocidos. |
| `alarms` | Estado actual de alarmas. |
| `TelemetrySamples` | Muestras numéricas históricas (sujetas a retención). |
| `AlarmHistory` | Historial de transiciones de alarmas (sujeto a retención). |
| `TopologyLayouts` | Nodos y enlaces del editor `Signal Flow`. |
| `Salvos` | Macros de enrutamiento multi-equipo. |
| `AuditLogs` | Registro de auditoría (sujeto a retención). |

### Backup recomendado

- **Docker**: realiza copia del directorio `./data` (contiene `broadcast.db`), `./profiles` y `./simulators` si usas escenarios propios.
- **Local**: detén la app con `.\run.ps1 -stop` y copia `broadcast_monitor.db` (o la ruta definida en `ConnectionStrings:BroadcastDb`).

### Diagnóstico rápido

| Síntoma | Dónde mirar / qué comprobar |
| :--- | :--- |
| Un equipo no arranca o devuelve `400 Bad Request` | Verifica `DriverType`, que `ProfilePath` exista en `profiles/` (solo nombre `.json`, sin `..`) y que `SettingsJson` sea JSON válido. |
| `409 Conflict` al hacer `Take` | La salida puede estar bloqueada (`IRouterLockControl`), o el equipo no está conectado. Revisa `AlarmConsole` y `AuditLogs`. |
| En Docker no conecta con el simulador | Usa `Host: "broadcast-simulators"` en lugar de `localhost` y confirma que el perfil `--profile simulators` esté levantado. |
| `run.ps1` falla o SignalR no conecta en local | Revisa `logs/api.err.log` y `logs/web.err.log` y confirma respuesta de `http://localhost:5000/api/health`. |
| `401 Unauthorized` o `403 Forbidden` | Si `Auth:Enabled: true`, inicia sesión en `LoginModal` o envía `X-Api-Key` / `Authorization: Bearer` con un rol suficiente (`Viewer` / `Operator` / `Admin`). |

