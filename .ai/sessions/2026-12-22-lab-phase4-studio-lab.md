# Sesión 2026-12-22 — Broadcast Lab Fase 4 (*Studio Lab* Orchestrator)

## Objetivo
Implementar `.ai/specs/lab-phase4-studio-lab-orchestrator.md` siguiendo SDD, TDD y `AGENTS.md`: servidor HTTP de control opcional en `tools/Broadcast.Simulators` (`--control-port`), 2 escenarios declarativos en `simulators/lab/`, servicio idempotente `IStudioLabService`/`StudioLabService`, endpoints `/api/lab/*` deshabilitados por defecto en `Production` y consola `StudioLabDrawer.tsx` en `web/`.

## Cambios Clave
- **Simuladores (`tools/Broadcast.Simulators` + `simulators/lab/`)**: `FaultInjector.SetExtraLatency`, métodos por dispositivo en `SimulatorHostManager`, `SimulatorControlHttpServer.cs` (`TcpListener`, `GET /control/status`, `POST /control/faults`), flag `--control-port` en `Program.cs`, y escenarios `productora-tv-basica.json` y `cadena-broadcast-sdi-ip.json`.
- **Dominio/Contratos/Infraestructura**: `StudioLab.cs`, `IStudioLabService.cs`, `StudioLabOptions.cs`, `StudioLabService.cs` (siembra idempotente de equipos/topología/salvos, fallos in-process en `ISignalSourceProvider` y reenvío externo vía `IHttpRestTransport`).
- **API (`Broadcast.Api`)**: `StudioLabEndpoints.cs` (`GET /api/lab/scenarios`, `POST /api/lab/scenarios/{id}/apply`, `POST /api/lab/faults`, auditoría `LAB_APPLY`/`LAB_FAULT`, difusión SignalR `TopologyUpdated`, bloqueado en `Production` salvo `StudioLab:Enabled=true`), copia de `simulators/lab/**/*.json` en `.csproj` y DI en `Program.cs`. **0 cambios** en `Transports`/`Protocols`/`Drivers`.
- **Frontend (`web/`)**: tipos/API, `StudioLabDrawer.tsx`, botón `Studio Lab` condicional en `StatusBar.tsx`, cableado en `App.tsx` y estilos en `styles.css`.
- **Tests (`tests/Broadcast.Tests`)**: `StudioLabOrchestratorTests.cs` (servidor de control efímero, aplicación idempotente, fallos in-process y externos vía fake `IHttpRestTransport`, bloqueo en `Production` y RBAC).

## Verificación
- `dotnet build -c Release BroadcastMonitor.sln`: **0 advertencias, 0 errores**.
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: **169/169 superadas** (0 fallidas, 0 omitidas).
- `npm run build --prefix web`: **exit 0** (`tsc -b && vite build`).
- Auditoría `AGENTS.md`: **0** OIDs SNMP literales, **0** sockets/`ITransport` en `Broadcast.Api`.

## Siguiente Paso
Todas las 4 fases de **Broadcast Studio Lab** están completas. Reiniciar `Broadcast.Api` y probar ambos escenarios desde el botón `Studio Lab` en la UI.
