# Sesión 2026-12-20 — Fase 4: Docker Compose para Simuladores y `--bind`

- **Objetivo**: Añadir soporte de `--bind` / `SIMULATOR_BIND_ADDRESS`, `tools/Broadcast.Simulators/Dockerfile`, servicio opcional `broadcast-simulators` (`profiles: ["simulators"]`) en `docker-compose.yml` y actualizar `README.md`.
- **Spec**: `.ai/specs/simulator-docker-compose.md` (`done`).

## Cambios Clave
- `tools/Broadcast.Simulators/SimulatorHostManager.cs`: parámetro opcional `IPAddress? bindAddress = null` en `FromScenario`.
- `tools/Broadcast.Simulators/Program.cs`: flag `--bind` / `SIMULATOR_BIND_ADDRESS` (default `127.0.0.1`).
- `tools/Broadcast.Simulators/Dockerfile`: multi-stage (`dotnet/sdk:10.0` → `dotnet/runtime:10.0`), `SIMULATOR_BIND_ADDRESS=0.0.0.0`, `CMD ["--scenario", "/app/simulators/studio-a.json"]`.
- `docker-compose.yml`: servicio opcional `broadcast-simulators` (`profiles: ["simulators"]`, puertos `9990`, `8910`, `40001/tcp`, `40001/udp`, volumen `./simulators:/app/simulators:ro`).
- `.dockerignore`: eliminado `tools` para permitir contexto de build de simuladores.
- `README.md`: documentados TSL UMD, perfiles/presets/escenarios/hotkeys de simuladores y `--profile simulators` en Docker Compose.
- `tests/Broadcast.Tests/SimulatorScenariosTests.cs`: añadido `SimulatorHostManager_SupportsAnyBindAddress_ForContainerNetworking`.

## Verificación
- `dotnet build BroadcastMonitor.sln`: **0 advertencias, 0 errores**.
- `dotnet test BroadcastMonitor.sln --no-build`: **101/101 superadas** (0 fallidas, 0 omitidas, 4 s).
- `npm run build --prefix web`: **exit 0** (`tsc -b && vite build`).

## Siguiente Paso
- Hacer commit de la Fase 4 si el usuario lo confirma.
