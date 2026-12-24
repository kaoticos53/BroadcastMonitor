# Plan & Spec: Custom Panels Studio (Editor Híbrido Grid + Canvas Libre)

- **Slug**: `custom-panels-studio`
- **Estado**: `done`
- **Fecha**: `2026-12-24`

## 1. Objetivo y No-Objetivos
- **Objetivo**:
  - Diseñar e implementar un **Editor de Paneles y Formularios Personalizados** híbrido (`Grid` 12-col + `Canvas` libre con *snap-to-grid* `16px`) para equipos individuales y paneles globales multi-equipo.
  - Soportar múltiples vistas/pestañas por equipo o panel global, plantillas reutilizables (`isTemplate` / `blueprintId`), persistencia en SQLite (`CustomPanels`), exportación/importación JSON e integración en `PlantPresets`.
  - Proveer un *Widget Registry* reutilizable con *Data Binding* guiado a variables SNMP/telemetría (`Parameter`), `Alarms`, `Crosspoints` y acciones (`Command` / `Salvo` / `IntercomKey` / `Poll`).
- **No-objetivos**:
  - No se añaden dependencias pesadas de drag & drop; el modo `Canvas` usa puntero nativo con *snap-to-grid* `16px` y `Resize` en esquina.
  - No se rompe ningún panel existente (`Operations`, `Virtual Studio`, `Signal Flow`).

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | `CustomPanel.cs` (`PanelLayoutMode`, `PanelScope`, `CustomWidgetType`, `CustomWidgetBinding`, `CustomWidgetDefinition`, `CustomPanelDefinition`). | Sí |
| `Broadcast.Contracts` | `ICustomPanelRepository.cs` (`GetAllAsync`, `GetByIdAsync`, `SaveAsync`, `DeleteAsync`). | Sí |
| `Broadcast.Infrastructure` | `CustomPanelEntity.cs`, `SqliteCustomPanelRepository.cs`, tabla `CustomPanels` (`CREATE TABLE IF NOT EXISTS` en `Program.cs`), inclusión opcional en `PlantPreset`. | Sí |
| `Broadcast.Api` | `CustomPanelEndpoints.cs` (`/api/panels`, `/api/panels/{id}`, `/api/panels/{id}/apply-to-device/{deviceId}`, `/api/panels/export`, `/api/panels/import`). | Sí |
| `web/` | `CustomPanelsView.tsx` (pestaña `Paneles` + embebible en `Operations` por equipo), `WidgetRegistry.tsx` (KPI/Gauge, Gráfica `Recharts`, Tabla SNMP/Walk, Alarmas/LED, Botón Acción, Mini-Matriz), `WidgetInspectorDrawer.tsx`, `CustomPanelTemplatesModal.tsx`. | Sí |

## 3. Fases de Implementación y Plan TDD

### Fase 1 — Dominio, Persistencia SQLite y API (`/api/panels`)
- `Broadcast.Core/CustomPanel.cs`, `Broadcast.Contracts/Persistence/ICustomPanelRepository.cs`.
- `CustomPanelEntity` + `SqliteCustomPanelRepository` + tabla `CustomPanels` en `Program.cs`.
- `CustomPanelEndpoints.cs`: CRUD completo (`Viewer+` lectura, `Admin` edición/borrado), clonado desde plantilla (`POST /api/panels/{templateId}/instantiate`), y `AuditLog`.
- **TDD**: `CustomPanelTests.cs` (persistencia SQLite, plantillas por `blueprintId`, instanciación remapeando `deviceId`, RBAC).

### Fase 2 — Motor de Widgets y Data Binding en Tiempo Real (`web/`)
- Tipos en `web/src/types/broadcast.ts` y métodos en `web/src/services/apiClient.ts`.
- `WidgetRegistry.tsx` con los 6 widgets reutilizables conectados en vivo al estado SignalR (`parametersByDevice`, `alarms`, `crosspointsByDevice`, `portsByDevice`):
  1. `kpi_gauge`: valor actual, unidad, barra/arco con umbrales `warning`/`critical`.
  2. `timeseries_chart`: gráfica `Recharts` multi-serie con buffer en vivo de las últimas muestras.
  3. `data_table`: tabla filtrable para parámetros/métricas `Walk` de SNMP o estado de puertos.
  4. `alarm_led`: LED de estado + lista de alarmas filtrada por equipo/severidad.
  5. `action_button`: botón configurable para `ExecuteCommand`, `ExecuteSalvo`, `PollNow` o `SetIntercomKey`.
  6. `router_mini`: matriz compacta `N×M` sobre `IRouterControl`.

### Fase 3 — Editor Híbrido (`Grid` + `Canvas` Libre), Vistas Múltiples y Plantillas
- `CustomPanelsView.tsx`:
  - Selector de ámbito (**Panel Global Multi-Equipo** o **Equipo concreto** con múltiples vistas/pestañas).
  - Toggle **Operación / Edición** y cambio de layout **Grid 12-Col ↔ Canvas Libre (`snap 16px`)**.
  - En modo Edición: paleta `+ Añadir Widget`, arrastre/redimensionado en `Canvas` o `colSpan/rowSpan` en `Grid`, e inspector lateral guiado (**Equipo → Variable/Alarma/Acción** autocompletado).
  - Gestión de **Plantillas reutilizables** (guardar panel como plantilla, crear desde plantilla asociada a `blueprintId` remapeando automáticamente el `deviceId`), **Exportar/Importar JSON** e integración en `Operations` cuando el equipo seleccionado tenga vistas personalizadas.
- **TDD**: `CustomPanelsView.test.tsx` (renderizado de widgets con datos en vivo, cambio `Grid`/`Canvas`, creación/guardado y aplicación de plantilla).
