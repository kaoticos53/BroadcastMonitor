# Sesión 2026-12-24 — Custom Panels Studio, Tablas, Operaciones y Pack Widgets

## Objetivo
- Implementar Custom Panels Studio (Grid 12-col + Canvas 16px), editor JSON con resaltado, mejoras de DataTable, RouterMini, Operaciones colapsable/reordenable y pack de widgets MCR/Infraestructura.

## Cambios clave
- `Broadcast.Core` / `Contracts` / `Infrastructure` / `Api`: `CustomPanel.cs`, `ICustomPanelRepository.cs`, `CustomPanelEntity.cs`, `SqliteCustomPanelRepository.cs`, `CustomPanelEndpoints.cs`, `AppDbContext.cs`, `Program.cs`.
- `web/src/components/panels/`: `CustomPanelsView.tsx`, `WidgetRegistry.tsx`, `DataTableEditorModal.tsx`, `canvasLayoutUtils.ts`, `widgets/InfraAndMcrWidgets.tsx`.
- `web/src/components/`: `CollapsibleOpsPanel.tsx`, `JsonEditorModal.tsx`, `CatalogEditorModal.tsx`, `DeviceConfigModal.tsx`, `App.tsx`, `styles.css`.
- Tests: `CustomPanelTests.cs`, `CustomPanelsView.test.tsx`, `canvasLayoutUtils.test.ts`, `InfraAndMcrWidgets.test.tsx`, `JsonEditorModal.test.tsx`.

## Decisiones
- Serialización JSON en `WidgetsJson` para `TableColumns`/`TableRows` y los 9 tipos nuevos sin migración SQLite.
- `RouterMini` reutiliza `RouterMatrixPanel` completo con carga/refresco automático de puertos y crosspoints.
- En Operaciones, `Vistas Personalizadas` no muestra paneles si no hay casillas marcadas y persiste orden/colapso en `localStorage`.

## Verificación
- `dotnet build -c Release BroadcastMonitor.sln`: 0 advertencias, 0 errores.
- `dotnet test -c Release BroadcastMonitor.sln --no-build --filter CustomPanelTests`: 2/2 superados.
- `npm run build --prefix web`: `tsc -b && vite build` salida 0.
- `npm test --prefix web`: 26 archivos / 77 tests superados.
