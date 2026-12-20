# Spec: Fase 4 — Docker Compose para Simuladores (`profiles: ["simulators"]`) y `--bind`

- **Slug**: `simulator-docker-compose`
- **Estado**: `done`
- **Fecha**: `2026-12-20`

## 1. Objetivo y No-Objetivos
- **Objetivo**: Permitir levantar el laboratorio completo (App + Simuladores) con `docker compose --profile simulators up -d --build`, añadiendo soporte de `--bind` / `SIMULATOR_BIND_ADDRESS` (`0.0.0.0` en contenedor, `127.0.0.1` en local), `tools/Broadcast.Simulators/Dockerfile`, servicio opcional `broadcast-simulators` en `docker-compose.yml` y actualización de `README.md`.
- **No-objetivos**: No modifica `src/` ni `web/`, ni cambia el arranque por defecto `docker compose up -d` (que solo levanta `broadcast-monitor`).

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `src/*` | Ninguno. | N/A |
| `tools/Broadcast.Simulators` | `bindAddress` opcional en `SimulatorHostManager.FromScenario`, flag `--bind` / `SIMULATOR_BIND_ADDRESS` en `Program.cs`, `Dockerfile`. | Sí (solo `Broadcast.Protocols`) |
| Raíz | `docker-compose.yml` (perfil `simulators`), `.dockerignore` (permitir `tools/`), `README.md`. | N/A |
| `tests/Broadcast.Tests` | `SimulatorScenariosTests.SimulatorHostManager_SupportsAnyBindAddress_ForContainerNetworking`. | Sí |

## 3. Contratos, DTOs o Esquema Declarativo
- Variable `SIMULATOR_BIND_ADDRESS` (default `127.0.0.1` en local, `0.0.0.0` en contenedor) / CLI `--bind <ip>`.
- Servicio Compose `broadcast-simulators` bajo `profiles: ["simulators"]`, puertos `9990`, `8910`, `40001/tcp`, `40001/udp`, volumen `./simulators:/app/simulators:ro`.
- Confirmación de reglas: sin `IDevice` monolítica, sin OIDs SNMP literales en `.cs`, sin sockets en `Broadcast.Api`.

## 4. Plan TDD (Red → Green → Refactor)
- [x] **Red**: `SimulatorHostManager_SupportsAnyBindAddress_ForContainerNetworking`.
- [x] **Green**: Implementar `bindAddress` en `SimulatorHostManager` y `--bind`/`SIMULATOR_BIND_ADDRESS` en `Program.cs`, crear `tools/Broadcast.Simulators/Dockerfile`, actualizar `docker-compose.yml`, `.dockerignore` y `README.md`.
- [x] **Refactor**: 0 warnings, verificar `dotnet build`, `dotnet test` y `npm run build --prefix web`.

## 5. Criterios de Aceptación
- [x] `SimulatorHostManager.FromScenario(scenario, IPAddress.Any)` arranca los simuladores y acepta conexiones TCP en loopback.
- [x] `tools/Broadcast.Simulators/Dockerfile` y `docker-compose.yml` configuran el laboratorio opcional bajo `--profile simulators`.
- [x] `README.md` documenta los perfiles, presets, escenarios, chaos hotkeys y Docker Compose con simuladores.
- [x] `dotnet build`, `dotnet test` y `npm run build --prefix web` terminan con código 0.
