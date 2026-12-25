# CURRENT_STATE.md

- **Última actualización**: 2026-12-25
- **Base en Git**: commit `a1b5e14` (`master`, Pasos 1–3 commiteados) + Paso 4 sin commitear.

## Completado (Reorganización completa Pasos 1–4)
- **Paso 1 (`7aacda2`)**: `MonitoringEndpoints.cs` → 7 módulos `*Endpoints.cs` en `src/Broadcast.Api/Endpoints/`.
- **Paso 2 (`22c31a3`)**: `styles.css` → 9 módulos en `web/src/styles/`; `types/broadcast.ts` → 6 módulos acíclicos + barrel; `services/apiClient.ts` → `httpClient.ts` + 6 `*Api.ts`.
- **Paso 3 (`a1b5e14`)**: descompuestos `CustomPanelsView.tsx` (`894`), `App.tsx` (`461`) y `TopologyView.tsx` (`3.044`).
- **Paso 4 — Carpetas por dominio (en working tree)**:
  - `src/Broadcast.Core/`: `Devices/`, `Routing/`, `Topology/`, `Telemetry/`, `Panels/`, `System/` (0 `.cs` sueltos; mismo namespace).
  - `src/Broadcast.Contracts/`: `Transport/`, `Devices/`, `Routing/`, `Runtime/`, `Events/`, `Persistence/` (0 `.cs` sueltos; mismo namespace).
  - `src/Broadcast.Infrastructure/Persistence/`: `Db/`, `Entities/`, `Repositories/` (0 `.cs` sueltos).
  - `web/src/components/`: 47 archivos movidos a `topology/`, `operations/`, `routing/`, `devices/`, `config/`, `studio/`, `common/` (junto a `panels/` y `simulators/`; 0 archivos sueltos, 119 imports reescritos).
  - Spec cerrada: `.ai/specs/refactor-domain-folders.md`.

## Siguiente paso
- Commit del Paso 4 cuando el usuario lo indique.

## Verificación reciente
- `dotnet build BroadcastMonitor.sln`: 0 advertencias, 0 errores (salida 0).
- `dotnet test BroadcastMonitor.sln --no-build`: 299/299 superados, 0 errores, 0 omitidos (salida 0).
- `npm run build --prefix web`: `tsc -b && vite build` salida 0 (`767 modules transformed`, `index-DFWb7sN_.css`: `85.07 kB`).
- `npm test --prefix web`: 26/26 archivos, 77/77 tests superados (salida 0).
