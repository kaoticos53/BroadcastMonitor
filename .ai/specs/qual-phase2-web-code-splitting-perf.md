# Spec: Fase D2 — Code-Splitting y Optimización de Bundle en `web/`

- **Slug**: `qual-phase2-web-code-splitting-perf`
- **Estado**: `draft`
- **Fecha**: `2026-12-22`
- **Roadmap**: [evolution-roadmap.md](evolution-roadmap.md)

## 1. Objetivo y No-Objetivos
- **Objetivo**: Reducir el tamaño de descarga inicial de `web/` (actualmente ~1,12 MB en un único chunk con warning de Rollup > 500 kB) mediante carga diferida (`React.lazy` + `Suspense`) de vistas y paneles pesados y `manualChunks` en `vite.config.ts`.
- **No-objetivos**: No incluye SSR, service workers/PWA ni cambios de backend.

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.*` | Ninguno. | N/A |
| `web/vite.config.ts` | Añadir `build.rollupOptions.output.manualChunks` para separar `vendor-react`, `vendor-xyflow`, `vendor-recharts` y `vendor-signalr`. | Sí |
| `web/src/App.tsx` | Convertir a `React.lazy` + `<Suspense fallback={...}>` los componentes pesados: `TopologyView`, `VirtualStudioView`, `AuditLogPanel`, `DeviceDetailPanel`, `VideohubSetupPanel` y `StudioLabDrawer`. | Sí |

## 3. Contratos, DTOs o Esquema Declarativo
- Ningún cambio en contratos HTTP/SignalR.
- Exportaciones nombradas adaptadas con `.then((m) => ({ default: m.ComponentName }))` sin alterar las firmas públicas de los componentes.
- **Confirmación de reglas**: sin cambios en backend ni violaciones de `AGENTS.md`.

## 4. Plan TDD / Verificación
- [ ] **Baseline (Red)**: registrar los tamaños actuales de `dist/assets/*.js` y el warning de chunks > 500 kB de `npm run build --prefix web`.
- [ ] **Green**: aplicar `manualChunks` en `web/vite.config.ts` y `React.lazy` + `Suspense` en `web/src/App.tsx`.
- [ ] **Refactor**: verificar que no se pierde estado al alternar pestañas ni hay parpadeos bruscos; ejecutar `npm run build --prefix web` (y `npm test --prefix web` si D1 ya está aplicado).

## 5. Criterios de Aceptación
- [ ] `npm run build --prefix web` termina con código 0 y **sin** warning de Rollup por chunks > 500 kB.
- [ ] El chunk principal de la aplicación baja sustancialmente (objetivo: < 250 kB sin gzip).
- [ ] Todas las vistas diferidas cargan limpiamente con su fallback `<Suspense>` sin errores en consola.
