# Sesión 2026-12-25 — Reorganización de carpetas por dominio (Paso 4)

## Objetivo
- Commitear el Paso 3 y eliminar carpetas planas sobrecargadas en `Broadcast.Core`, `Broadcast.Contracts`, `Broadcast.Infrastructure/Persistence` y `web/src/components/` usando `git mv` sin cambiar namespaces ni comportamiento.

## Cambios clave
- Commit Paso 3: `a1b5e14` (`refactor(web): decompose CustomPanelsView, App, and TopologyView`).
- `src/Broadcast.Core/`: subcarpetas `Devices/`, `Routing/`, `Topology/`, `Telemetry/`, `Panels/`, `System/` (0 `.cs` sueltos).
- `src/Broadcast.Contracts/`: subcarpetas `Transport/`, `Devices/`, `Routing/`, `Runtime/` junto a `Events/` y `Persistence/` (0 `.cs` sueltos).
- `src/Broadcast.Infrastructure/Persistence/`: subcarpetas `Db/`, `Entities/`, `Repositories/` (0 `.cs` sueltos).
- `web/src/components/`: 47 archivos movidos a `topology/`, `operations/`, `routing/`, `devices/`, `config/`, `studio/`, `common/` junto a `panels/` y `simulators/` (0 archivos sueltos). 119 imports/mocks relativos reescritos en 46 archivos.
- Spec SDD: `.ai/specs/refactor-domain-folders.md` (`done`); mapa actualizado en `.ai/MEMORY.md`.

## Decisiones
- Conservar todos los namespaces .NET (`Broadcast.Core`, `Broadcast.Contracts`, `Broadcast.Infrastructure.Persistence`) y los proyectos `.csproj` SDK-style intactos.
- Reescritura determinista de imports estáticos (`from '...'`), dinámicos (`import('...')`) y `vi.mock('...')` en `web/src/`.

## Verificación
- `dotnet build BroadcastMonitor.sln`: 0 advertencias, 0 errores (salida 0).
- `dotnet test BroadcastMonitor.sln --no-build`: 299/299 superados, 0 errores, 0 omitidos (salida 0).
- `npm run build --prefix web`: salida 0 (`767 modules transformed`, `index-DFWb7sN_.css`: `85.07 kB`).
- `npm test --prefix web`: 26/26 archivos, 77/77 tests superados (salida 0).

## Siguiente paso
- Commit del Paso 4 cuando el usuario lo solicite.
