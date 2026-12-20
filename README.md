# BroadcastMonitor

Plataforma modular de control y monitorización en tiempo real de equipos broadcast (matrices de vídeo, multiviewers, servidores y hardware genérico vía SNMP, TCP, UDP y puerto Serie).

Construida con **Clean Architecture estricta** en 7 proyectos (.NET 10 / C#, Minimal APIs, SignalR, `System.Threading.Channels`, EF Core + SQLite) y frontend **React 19 + TypeScript + Vite** (`recharts`, `@xyflow/react`, `@microsoft/signalr`).

---

## Características Principales

- **Matrices de vídeo (genéricas vía `IRouterControl`)**:
  - **Blackmagic Videohub** (TCP `9990`, ventana FIFO, bloqueos, reconexión automática y alarma `CONNECTION_LOST`).
  - **Pro-Bel SW-P-08** (TCP `8910`, protocolo binario con `DLE STX`/`ETX`, *byte stuffing* y checksum C2 mod 256).
  - **Matriz XY interactiva** con etiquetas reales, filtros rápidos, resaltado de crosspoint activo y *Take* con un clic.
- **Monitorización SNMP declarativa**: perfiles JSON en `profiles/` (`generic-mib2.json`, `windows-lhm.json`), sin OIDs literales en C#.
- **Histórico y retención automática**: `TelemetrySamples` y `AlarmHistory` en SQLite escritos en lote sin bloquear `IEventBus`, limpieza configurable (`Retention:Days`, default `30`) y gráficas `recharts` (`15m`/`1h`/`24h`).
- **Sinóptico / Flujo de señal**: diagrama interactivo con `@xyflow/react`, nodos coloreados en tiempo real vía SignalR y disposición persistida en SQLite (`GET/PUT /api/topology`).
- **Configuración en caliente**: CRUD de dispositivos en SQLite (`/api/config/devices`) y auto-arranque dinámico con `IDriverFactory`.

---

## Ejecución en Local

### Requisitos
- **.NET 10 SDK**
- **Node.js 22+** y **npm**
- **PowerShell** (opcional, para `run.ps1`)

### Compilar y Testear
```powershell
dotnet build BroadcastMonitor.sln
dotnet test BroadcastMonitor.sln
npm install --prefix web
npm run build --prefix web
```

### Arrancar (script rápido en Windows)
Inicia backend (`http://localhost:5000`) y frontend (`http://localhost:5173`):
```powershell
.\run.ps1
.\run.ps1 -stop
```

### Arrancar en dos terminales
```powershell
# Terminal 1 — Backend API (http://localhost:5000)
dotnet run --project src/Broadcast.Api --launch-profile http

# Terminal 2 — Frontend UI (http://localhost:5173)
npm run dev --prefix web
```

> En `Development` se activan equipos simulados (`sim-router-1` y `sim-server-1`). Para desactivarlos:
> `dotnet run --project src/Broadcast.Api --launch-profile http -- --Simulation:Enabled=false`

### Simuladores de Equipos (`tools/Broadcast.Simulators`)
```powershell
# Blackmagic Videohub TCP (por defecto 9990, tamaño configurable, p. ej. 40x40)
dotnet run --project tools/Broadcast.Simulators -- --protocol videohub --port 9990 --inputs 40 --outputs 40

# Pro-Bel SW-P-08 TCP (por defecto 8910)
dotnet run --project tools/Broadcast.Simulators -- --protocol swp08 --port 8910 --inputs 16 --outputs 16

# TSL UMD v3.1/v5.0 UDP o TCP (por defecto 40001)
dotnet run --project tools/Broadcast.Simulators -- --protocol tslumd --version 5.0 --transport tcp --port 40001
```
Teclas en consola: `[D]` simular caída, `[R]` volver a escuchar, `[T]` emitir UMD de prueba (en TSL UMD), `[S]` estado, `[Q]` salir.

---

## Despliegue con Docker Compose

### Levantar el stack
```bash
docker compose up -d --build
```
La aplicación completa (API + SignalR + SPA React compilada en `wwwroot`) quedará disponible en **`http://localhost:8080`**.

### Comandos útiles
```bash
# Ver logs
docker compose logs -f

# Detener y eliminar contenedor (los datos en ./data se conservan)
docker compose down
```

### Volúmenes y variables de entorno
- **`./data:/app/data`**: persistencia de la base de datos SQLite (`broadcast.db`).
- **`./profiles:/app/profiles:ro`**: perfiles SNMP JSON montados en solo lectura; permite añadir o editar perfiles sin reconstruir la imagen.
- **`ConnectionStrings__BroadcastDb`**: por defecto `Data Source=/app/data/broadcast.db`.
- **`Retention__Days`**: días de retención del histórico (por defecto `30`).
- **`Broadcast__ProfilesDirectory`**: por defecto `/app/profiles`.

---

## Documentación

- [AGENTS.md](AGENTS.md) — reglas de arquitectura Clean/SOLID, SDD/TDD y memoria.
- [SPEC_CORE.md](SPEC_CORE.md) — alcance del MVP y flujo de datos.
- [.ai/CURRENT_STATE.md](.ai/CURRENT_STATE.md) y [.ai/MEMORY.md](.ai/MEMORY.md) — estado actual, ADRs y pitfalls.
