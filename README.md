# BroadcastMonitor

Plataforma modular de control y monitorización en tiempo real de equipos broadcast (matrices de vídeo, multiviewers, servidores y hardware genérico vía SNMP, TCP, UDP y puerto Serie).

Construida con **Clean Architecture estricta** en 7 proyectos (.NET 10 / C#, Minimal APIs, SignalR, `System.Threading.Channels`, EF Core + SQLite) y frontend **React 19 + TypeScript + Vite** (`recharts`, `@xyflow/react`, `@microsoft/signalr`).

---

## Características Principales

- **Matrices de vídeo e IP (genéricas vía `IRouterControl` / `IRouterLockControl`)**:
  - **Blackmagic Videohub** (TCP `9990`, autodetección de tamaño/etiquetas/bloqueos, *Lock/Unlock*, ventana FIFO, reconexión automática y alarma `CONNECTION_LOST`).
  - **Pro-Bel SW-P-08** (TCP `8910`, protocolo binario con `DLE STX`/`ETX`, *byte stuffing* y checksum C2 mod 256).
  - **AMWA NMOS IS-04 v1.3 + IS-05 v1.1** (HTTP/REST + suscripciones WebSocket IS-04 con fallback automático a polling, SDP, `PATCH /staged` inmediato y desconexión de *receivers*).
  - **Matriz XY interactiva** con etiquetas reales, filtros rápidos, *Lock/Unlock* por capacidad, *Take* con un clic y **Salvos multi-crosspoint** persistidos en SQLite.
- **Tally / UMD (`ITallyDisplay`)**:
  - **TSL UMD v3.1 y v5.0** sobre UDP o TCP (`DLE/STX` `0xFE 0x02`), puerto `40001`, API `/api/devices/{id}/tallies`, panel UI y difusión `TallyChanged` en tiempo real por SignalR.
- **Monitorización SNMP declarativa**: perfiles JSON en `profiles/` (`generic-mib2.json`, `windows-lhm.json`, `ups-rfc1628.json`, `switch-ifmib.json`, `host-resources-rfc2790.json`), sin OIDs literales en C#.
- **Seguridad y auditoría (opcional)**: autenticación JWT HS256 / `X-Api-Key` configurable (`Auth:Enabled=false` por defecto), roles `Viewer`/`Operator`/`Admin`, modal de login y pestaña `Audit Log` (`AuditLogs` en SQLite con purga por retención).
- **CI/CD**: workflow de GitHub Actions en `.github/workflows/ci.yml` (`dotnet build`, `dotnet test`, `npm run build` y build Docker de ambas imágenes).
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

---

## Simuladores de Equipos (`tools/Broadcast.Simulators`)

Permite emular modelos concretos de hardware con perfiles JSON (`simulators/`), presets rápidos, escenarios multi-equipo e inyección de fallos/latencia:

```powershell
# Escenario multi-equipo completo (Videohub 40x40 + Sirius 32x32 + TSL v5 TCP + NMOS ST 2110)
dotnet run --project tools/Broadcast.Simulators -- --scenario simulators/studio-a.json

# Perfil JSON por modelo (incluyendo NMOS y modo chaos/QA)
dotnet run --project tools/Broadcast.Simulators -- --profile simulators/bmd-videohub-40x40.json
dotnet run --project tools/Broadcast.Simulators -- --profile simulators/nmos-studio-ip.json
dotnet run --project tools/Broadcast.Simulators -- --profile simulators/bmd-videohub-chaos.json

# Presets rápidos integrados (videohub-40x40 | swp08-32x32 | tsl-v5-multiviewer | nmos-st2110)
dotnet run --project tools/Broadcast.Simulators -- --preset videohub-40x40

# Modo manual por protocolo y dirección de escucha (--bind / SIMULATOR_BIND_ADDRESS)
dotnet run --project tools/Broadcast.Simulators -- --protocol videohub --port 9990 --inputs 40 --outputs 40 --bind 127.0.0.1
dotnet run --project tools/Broadcast.Simulators -- --protocol swp08 --port 8910 --inputs 16 --outputs 16
dotnet run --project tools/Broadcast.Simulators -- --protocol tslumd --version 5.0 --transport tcp --port 40001
dotnet run --project tools/Broadcast.Simulators -- --protocol nmos --port 8010 --inputs 8 --outputs 8
```

**Controles interactivos en consola:**
- **`[D]`**: simular caída de conexión y detener listeners.
- **`[R]`**: reanudar escucha.
- **`[F]`**: alternar pérdida de señal SDI en Input 1 (Videohub).
- **`[L]`**: alternar latencia artificial alta (`+400 ms`).
- **`[T]`**: emitir UMD de prueba (TSL UMD).
- **`[A]`**: añadir un *sender* dinámico (NMOS).
- **`[S]`**: mostrar estado actual.
- **`[Q]`**: salir.

---

## Despliegue con Docker Compose

### Solo aplicación (`http://localhost:8080`)
```bash
docker compose up -d --build
```

### Laboratorio completo con simuladores (`broadcast-monitor` + `broadcast-simulators`)
```bash
docker compose --profile simulators up -d --build
```
> Al añadir equipos desde la UI dentro de Docker, usa `broadcast-simulators` como **Host** con los puertos `9990` (Videohub 40×40), `8910` (SW-P-08 32×32), `8010` (NMOS ST 2110 IS-04/IS-05) y `40001` (TSL UMD v5.0 TCP). Los perfiles y escenarios de `./simulators` están montados en solo lectura (`/app/simulators:ro`) para editarlos sin reconstruir la imagen.

### Comandos útiles
```bash
# Ver logs
docker compose logs -f

# Detener y eliminar contenedores (los datos en ./data se conservan)
docker compose --profile simulators down
```

### Volúmenes y variables de entorno
- **`./data:/app/data`**: persistencia de la base de datos SQLite (`broadcast.db`).
- **`./profiles:/app/profiles:ro`**: perfiles SNMP JSON en solo lectura.
- **`./simulators:/app/simulators:ro`**: perfiles y escenarios JSON de simuladores (solo perfil `simulators`).
- **`ConnectionStrings__BroadcastDb`**: por defecto `Data Source=/app/data/broadcast.db`.
- **`Retention__Days`**: días de retención del histórico (por defecto `30`).
- **`Broadcast__ProfilesDirectory`**: por defecto `/app/profiles`.
- **`SIMULATOR_BIND_ADDRESS`**: por defecto `127.0.0.1` en local y `0.0.0.0` en el contenedor de simuladores.

---

## Documentación

- [AGENTS.md](AGENTS.md) — reglas de arquitectura Clean/SOLID, SDD/TDD y memoria.
- [SPEC_CORE.md](SPEC_CORE.md) — alcance del MVP y flujo de datos.
- [.ai/CURRENT_STATE.md](.ai/CURRENT_STATE.md) y [.ai/MEMORY.md](.ai/MEMORY.md) — estado actual, ADRs y pitfalls.
