# Spec: Fase D2 — Code-Splitting y Optimización de Bundle en `web/`

- **Slug**: `qual-phase2-web-code-splitting-perf`
- **Estado**: `done`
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
- [x] **Baseline (Red)**: registrado `index-B9kjBoPM.js` = `1,171.81 kB` (gzip `347.90 kB`) con warning Rollup `> 500 kB`.
- [x] **Green**: aplicados `manualChunks` en `web/vite.config.ts` (con normalización `\` → `/`) y `React.lazy` + `Suspense` en `web/src/App.tsx` (incluyendo `McrWallView`, `AutomationRulesPanel`, `NotificationsPanel`, `MediaRecorderPanel` y carga condicional de `StudioLabDrawer`).
- [x] **Refactor**: `index-SlZrHnIC.js` = **`76.37 kB`** (gzip `19.75 kB`, **-93.5 %**); `vendor-recharts` `428.25 kB`, `vendor-xyflow` `240.74 kB`, `vendor-react` `223.65 kB`, `vendor-signalr` `55.54 kB`, `TopologyView` `66.30 kB`. **0 warnings** de chunk > 500 kB.

## 5. Criterios de Aceptación
- [x] `npm run build --prefix web` termina con código 0 y **sin** warning de Rollup por chunks > 500 kB.
- [x] El chunk principal de la aplicación baja sustancialmente (`76.37 kB` < `250 kB` sin gzip).
- [x] `npm test --prefix web` sigue pasando (**6/6 suites, 13/13 tests**).
