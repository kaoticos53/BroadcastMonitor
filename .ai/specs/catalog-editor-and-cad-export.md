# Spec: Editor de Plantillas de Catálogo + Exportación CAD SVG/PDF y Cable Schedule CSV

- **Slug**: `catalog-editor-and-cad-export`
- **Estado**: `done`
- **Fecha**: `2026-12-24`

## 1. Objetivo y No-Objetivos
- **Objetivo**:
  - Enriquecer todas las plantillas de `catalog/*.json` con `acceptedMediaTypes` y `allowedProtocols` explícitos por puerto.
  - Exponer CRUD de plantillas (`PUT /api/catalog/{blueprintId}`, `DELETE /api/catalog/{blueprintId}`) en `CatalogEndpoints` y crear un **Editor de Plantillas (`CatalogEditorModal.tsx`)** en el frontend para crear, clonar, editar puertos/protocolos y borrar plantillas sin editar JSON a mano.
  - Añadir exportación de esquemas Signal Flow a **SVG vectorial**, **PDF / Imprimir** (con cajetín técnico y leyenda de señales) y **Cable Schedule CSV**.
- **No-objetivos**:
  - No se añaden dependencias de PDF en backend ni librerías pesadas en frontend; la exportación SVG/PDF y CSV se genera de forma determinista y pura en `web/src/utils/topologyExport.ts`.

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | Sin cambios adicionales (`PortBlueprint` ya soporta `AcceptedMediaTypes` y `AllowedProtocols`). | Sí |
| `Broadcast.Contracts` | `IDeviceCatalogProvider` añade `SaveAsync` y `DeleteAsync`. | Sí |
| `Broadcast.Infrastructure` | `JsonDeviceCatalogLoader` implementa `SaveAsync` y `DeleteAsync` con validación y protección de ruta. | Sí |
| `Broadcast.Api` | `CatalogEndpoints` añade `PUT/DELETE /api/catalog/{blueprintId}` (Admin + AuditLog) y `ValidateLinkAsync` usa `PortCompatibilityValidator.Validate`. | Sí |
| `catalog/` | Todas las plantillas JSON enriquecidas con `acceptedMediaTypes` y `allowedProtocols`. | Sí |
| `web/` | `CatalogEditorModal.tsx`, `topologyExport.ts`, `apiClient.ts`, `DeviceConfigModal.tsx`, `TopologyView.tsx`. | Sí |

## 3. Plan TDD (Red → Green → Refactor)
- [x] **Backend**: Test en `DeviceCatalogTests.cs` verificando `PUT/DELETE /api/catalog/{id}` (Admin vs Viewer) y validación de `acceptedMediaTypes`/`allowedProtocols`.
- [x] **Frontend**: Tests en `topologyExport.test.ts` (SVG con nodos/buses/cajetín y CSV con BOM/columnas de cableado) y `CatalogEditorModal.test.tsx`.
- [x] **Cierre**: `dotnet build -c Release BroadcastMonitor.sln`, `dotnet test -c Release BroadcastMonitor.sln --no-build`, `npm test --prefix web`, `npm run build --prefix web`.
