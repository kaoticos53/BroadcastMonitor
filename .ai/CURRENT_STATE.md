# CURRENT_STATE.md

- **Última actualización**: 2026-12-24
- **Base en Git**: commit `39fcf13` (`master`) + cambios locales sin commitear.

## Completado en working tree
- `JsonEditorModal` con resaltado de sintaxis y mejoras multi-señal/multi-protocolo en `CatalogEditorModal`.
- **Custom Panels Studio** (`Grid` 12-col + `Canvas` 16px, SQLite `CustomPanels`, `/api/panels`).
- **RouterMini**: embebe `RouterMatrixPanel` completo (`XY Matrix` / `Table`, niveles, filtros, bloqueos).
- **DataTable Personalizable**: columnas/filas dinámicas, texto fijo, variables de equipo, propiedades de app (`ip`, `endpoint`, `connectionState`, `alarmsCount`), reglas condicionales y simulación de LEDs (`DataTableEditorModal`).
- **Operaciones**: selector único o multi-panel de Vistas Personalizadas (vacío si no hay casillas marcadas) y paneles colapsables/reordenables (`CollapsibleOpsPanel`, `localStorage`).
- **Productividad Editor (Punto 2)**: Undo/Redo (`Ctrl+Z`/`Ctrl+Y`), Duplicar (`Ctrl+D`), selección múltiple (`Shift`/`Ctrl+Click`), alineación/distribución Canvas, rejilla `16px`, *snap guides*, copiar/pegar estilo y copiar/pegar celda.
- **Pack Widgets Puntos 3 y 4**: `GroupFrame`, `SectionHeader`, `ClockWidget`, `NavLinkButton`, `HealthHeartbeat`, `SignalPathMini`, `PowerSummary`, `SwitchPortStrip`, `DualAreaChart`.

## Verificación reciente
- `dotnet build -c Release BroadcastMonitor.sln`: 0 advertencias, 0 errores.
- `dotnet test -c Release BroadcastMonitor.sln --no-build --filter CustomPanelTests`: 2/2 superados.
- `npm run build --prefix web`: `tsc -b && vite build` salida 0.
- `npm test --prefix web`: 26 archivos / 77 tests superados.
