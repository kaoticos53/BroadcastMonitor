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

Anterior: [01 — Introducción y Arquitectura](01-introduccion.md) | [Índice](INDEX.md) | Siguiente: [03 — Interfaz Web de Operación](03-interfaz-web.md)
