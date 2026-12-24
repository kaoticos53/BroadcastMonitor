# Spec: Autoguardado de Signal Flow y Gestor Global de Configuraciones/Proyectos

- **Slug**: `autosave-and-workspace-presets`
- **Estado**: `done`
- **Fecha**: `2026-12-23`

## 1. Objetivo y No-Objetivos
- **Objetivo**:
  - Evitar pérdida de trabajo en **Signal Flow Topology** al cambiar de pestaña/menú o cerrar la página mediante autoguardado continuo con *debounce* (`700ms`), volcado inmediato con `keepalive` al desmontar/`pagehide` y recuerdo de la última hoja activa (`sessionStorage`).
  - Ofrecer un menú global (**`Proyectos / Configs`** en `StatusBar`) para guardar, cargar, actualizar, eliminar, exportar/importar JSON y reiniciar a proyecto en blanco toda la configuración de planta (`DeviceConfigurations`, `TopologyLayouts`, `PortLabels`, `Salvos`, `AutomationRules`).
- **No-objetivos**:
  - No se tocan `Broadcast.Transports`, `Broadcast.Protocols` ni `Broadcast.Drivers`.
  - No se exportan históricos de telemetría ni logs de auditoría en los presets.

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | Nuevo `PlantPreset.cs` con records inmutables de paquete y resumen. | Sí |
| `Broadcast.Contracts` | Nuevo `Persistence/IPlantPresetRepository.cs`. | Sí |
| `Broadcast.Transports` | Sin cambios. | N/A |
| `Broadcast.Protocols` | Sin cambios. | N/A |
| `Broadcast.Drivers` | Sin cambios. | N/A |
| `Broadcast.Infrastructure` | Nuevos `PlantPresetEntity.cs`, `SqlitePlantPresetRepository.cs` y `DbSet` en `AppDbContext.cs`. | Sí |
| `Broadcast.Api` | Nuevo `Endpoints/WorkspaceEndpoints.cs`, DTOs en `ApiDtos.cs`, registro DI y `CREATE TABLE IF NOT EXISTS "PlantPresets"` en `Program.cs`. | Sí (sin sockets) |
| `profiles/` | Sin cambios. | N/A |
| `web/` | Autoguardado en `TopologyView.tsx`, `WorkspaceConfigsModal.tsx`, botón en `StatusBar.tsx`, wiring en `App.tsx`, tipos y `apiClient.ts`. | Sí |

## 3. Contratos, DTOs o Esquema Declarativo
- Tabla SQLite `PlantPresets(Id PK, Name, Description, BundleJson, UpdatedAt)`.
- Endpoints `/api/workspaces`:
  - `GET /api/workspaces` (`Viewer`)
  - `GET /api/workspaces/current/export` (`Viewer`)
  - `POST /api/workspaces` (`Admin`)
  - `POST /api/workspaces/{id}/load` (`Admin`)
  - `POST /api/workspaces/import` (`Admin`)
  - `POST /api/workspaces/new-empty` (`Admin`)
  - `DELETE /api/workspaces/{id}` (`Admin`)

## 4. Plan TDD (Red → Green → Refactor)
- [ ] **Red**: `WorkspacePresetTests.cs` (persistencia SQLite + E2E save → reset → load → export/import) y tests de UI/autoguardado en `web/`.
- [ ] **Green**: Implementación mínima por capas.
- [ ] **Refactor**: 0 warnings, verificar `dotnet build`, `dotnet test`, `npm test --prefix web`, `npm run build --prefix web`.

## 5. Criterios de Aceptación
- [ ] Editar en Signal Flow y cambiar de menú guarda los cambios automáticamente y al volver se recupera la misma hoja y posiciones.
- [ ] Guardar un preset, crear un proyecto en blanco y volver a cargar el preset restaura equipos, jerarquía de esquemas, etiquetas de puerto, salvos y reglas de automatización.
- [ ] Exportación/importación JSON de workspace completo operativa y protegida por RBAC.
