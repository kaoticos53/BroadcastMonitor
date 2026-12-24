# Sesión 2026-12-23 — Autoguardado de Signal Flow y Gestor de Configuraciones/Proyectos

## Objetivo
Evitar pérdida de cambios al salir de **Signal Flow Topology** mediante autoguardado continuo + volcado `keepalive`, y crear un menú global (**`Proyectos / Configs`**) para guardar, cargar, actualizar, exportar, importar y reiniciar la configuración completa de planta y esquemas.

## Cambios Clave
- **Spec**: `.ai/specs/autosave-and-workspace-presets.md`.
- **Backend**:
  - `src/Broadcast.Core/PlantPreset.cs`.
  - `src/Broadcast.Contracts/Persistence/IPlantPresetRepository.cs`.
  - `src/Broadcast.Infrastructure/Persistence/{PlantPresetEntity,SqlitePlantPresetRepository}.cs`, `AppDbContext.cs`.
  - `src/Broadcast.Api/Models/ApiDtos.cs`, `src/Broadcast.Api/Endpoints/WorkspaceEndpoints.cs`, `src/Broadcast.Api/Program.cs`.
  - `tests/Broadcast.Tests/WorkspacePresetTests.cs`.
- **Frontend**:
  - `web/src/types/broadcast.ts`, `web/src/services/apiClient.ts`.
  - `web/src/components/TopologyView.tsx` (debounce `700ms`, flush `keepalive` en unmount/`pagehide`, `bm_last_topology_id` en `sessionStorage`, pill de estado).
  - `web/src/components/WorkspaceConfigsModal.tsx` + `WorkspaceConfigsModal.test.tsx`.
  - `web/src/components/StatusBar.tsx`, `web/src/App.tsx`, `web/src/styles.css`.
  - `web/src/components/TopologyView.render.test.tsx` (+ test de flush `keepalive` en unmount).

## Decisiones
- Los presets persisten en SQLite (`PlantPresets`) incluyendo equipos, jerarquía completa de esquemas, etiquetas de puerto, salvos y reglas de automatización (sin históricos de telemetría/auditoría).
- Al restaurar o importar, las topologías se guardan padres antes que hijos para respetar la validación anti-ciclos y de jerarquía.
- `keepalive: true` garantiza el guardado al cambiar de pestaña o cerrar la ventana sin bloquear la navegación.

## Verificación
- `dotnet build -c Release BroadcastMonitor.sln`: 0 advertencias, 0 errores.
- `dotnet test -c Release BroadcastMonitor.sln --no-build --filter "WorkspacePresetTests|TopologyHierarchyTests|TopologyTests"`: 16/16 superadas.
- `npm test --prefix web`: 16/16 suites, 53/53 tests superados.
- `npm run build --prefix web`: exit 0 (`WorkspaceConfigsModal` 7.30 kB, `TopologyView` 141.95 kB, `index` 103.54 kB).
- Auditoría `AGENTS.md`: `OIDs=0`, 0 cambios en `Transports`/`Protocols`/`Drivers`.

## Siguiente Paso
Reiniciar con `.\run.ps1` para aplicar la tabla `PlantPresets` sobre `broadcast_monitor.db`.
