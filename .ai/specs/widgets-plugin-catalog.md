# Spec: Catálogo de Widgets Reutilizables (`web/src/widgets/`)

## 1. Objetivo y no-objetivos
- **Objetivo**: Promover los 15 widgets de Paneles Personalizados a un catálogo autocontenido, tipado y categorizado en `web/src/widgets/` siguiendo el patrón *Widget Plugin*, para poder reutilizarlos en Custom Panels, Operations, MCR Wall u otras vistas sin depender de `components/panels/`.
- **No-objetivos**:
  - No se modifican proyectos `.NET`, contratos JSON ni endpoints HTTP/SignalR.
  - No se mueven las superficies completas de dominio en `web/src/components/{routing,devices,operations,studio}/`; los widgets que las reutilizan actúan como adaptadores finos.
  - No se cambia el comportamiento visual, CSS ni etiquetas existentes de los 15 widgets.

## 2. Impacto en capas
- **Backend (7 proyectos .NET)**: Sin cambios.
- **Frontend (`web/`)**:
  - `web/src/widgets/registry/`: contrato `WidgetPlugin`, registro `WIDGET_REGISTRY`, helpers `getWidgetsByCategory` / `createWidgetFromPlugin` y despachador `CustomWidgetRenderer`.
  - `web/src/widgets/{telemetry,control,status,infrastructure,layout}/`: 15 módulos de widget autocontenidos (renderer + defaults + inspector específico + `data-table/`).
  - `web/src/widgets/index.ts`: barrel público.
  - `web/src/components/panels/`: `PanelEditToolbar`, `CustomPanelsView` y `WidgetInspector` pasan a consumir `../../widgets` sin lógica hardcodeada por tipo. Se eliminan `WidgetRegistry.tsx`, `DataTableEditorModal.tsx` y `widgets/InfraAndMcrWidgets.tsx`.
  - `web/src/styles/custom-panels.css`: estilos compactos para grupos de categoría en la paleta.

## 3. Contratos y categorías
- Categorías: `telemetry` (`Telemetría`), `control` (`Control`), `status` (`Estado`), `infrastructure` (`Infraestructura`), `layout` (`Maquetación`).
- Cada widget exporta un objeto `WidgetPlugin` con `{ type, label, defaultTitle, category, defaultGrid, defaultCanvas, createDefaults?, Renderer, Inspector? }`.
- Sin importaciones circulares: los widgets importan tipos exclusivamente desde `registry/types.ts`; `registry/widgetRegistry.ts` importa los 15 plugins.

## 4. Criterios de aceptación y pruebas TDD
- Los 15 `CustomWidgetType` están registrados en `WIDGET_REGISTRY` con categoría válida y sin duplicados.
- `getWidgetsByCategory()` devuelve todos los widgets agrupados por categoría sin omitir ninguno.
- `createWidgetFromPlugin()` genera tamaños, bindings y propiedades iniciales equivalentes a la implementación previa (incluyendo fallback `RouterControl` en `RouterMini`, `portCount: 16` en `SwitchPortStrip`, `timezoneMode: 'Local'` en `ClockWidget`, `textSize: 'lg'` en `SectionHeader`).
- `CustomWidgetRenderer` renderiza un fallback legible ante un tipo desconocido.
- `npm run build --prefix web`, `npm test --prefix web`, `dotnet build` y `dotnet test` finalizan con código de salida 0.
