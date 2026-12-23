# Spec: Fase D1 — Suite de Tests Frontend (`Vitest` + Testing Library)

- **Slug**: `qual-phase1-frontend-vitest-suite`
- **Estado**: `done`
- **Fecha**: `2026-12-22`
- **Roadmap**: [evolution-roadmap.md](evolution-roadmap.md)

## 1. Objetivo y No-Objetivos
- **Objetivo**: Incorporar pruebas unitarias y de componentes en `web/` con **Vitest + `@testing-library/react` + `@testing-library/jest-dom` + `@testing-library/user-event` + `jsdom`**, integrándolas en el pipeline de CI (`.github/workflows/ci.yml`).
- **No-objetivos**: No incluye pruebas E2E con Playwright/Cypress ni tests de backend.

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.*` | Ninguno. | N/A |
| `web/` | Dependencias `devDependencies` (`vitest`, `@testing-library/react`, `@testing-library/jest-dom`, `@testing-library/user-event`, `jsdom`), `vitest.config.ts`, `src/test/setup.ts`, scripts `"test"` y `"test:watch"` en `package.json` y 5 suites iniciales en `src/**/*.test.{ts,tsx}`. | Sí |
| `.github/workflows/ci.yml` | Añadir paso `npm test --prefix web` tras `npm ci` / antes de `npm run build`. | Sí |

## 3. Suites Iniciales Obligatorias
1. `web/src/utils/portMedia.test.ts`: etiquetas y validación de compatibilidad (`Sdi3G`/`Sdi6G`/`Sdi12G`, `OpticalSdi`, `FiberSt2110`, `UsbVideo`, `AcPower`).
2. `web/src/utils/topologyLayout.test.ts`: `computeHierarchicalLayout` (orden L→R y ciclos) + `inferSignalTypeFromPortMedia`.
3. `web/src/utils/signalPath.test.ts`: trazado multi-salto y `computeFaultImpact` (excluyendo `Control`).
4. `web/src/components/RouterMatrixPanel.test.tsx`: cambio de niveles `Video`/`Monitoring`/`Serial` (entradas `Video` en nivel `Monitoring`), locks `O`/`L` y botón `Force (F)` visible solo para `Admin`.
5. `web/src/components/VideohubSetupPanel.test.tsx`: 4 sub-pestañas, deshabilitado en modo `Viewer`, exportación/importación CSV con manejo de errores y `Force Unlock (F)` solo para `Admin`.

## 4. Plan TDD (Red → Green → Refactor)
- [x] **Red**: configurado Vitest (`vitest.config.ts`, `src/test/setup.ts`) y creadas 6 suites (`5` obligatorias + `TopologyContextMenu.test.tsx` de C2).
- [x] **Green**: ajustados selectores de test y tipado `RouterConfigurationSnapshot` (`videoInputStatuses`/`videoOutputStatuses`) — **6/6 suites, 13/13 tests en verde**.
- [x] **Refactor**: integrado `npm test --prefix web` en `.github/workflows/ci.yml` y verificados `npm test --prefix web` + `npm run build --prefix web` con exit 0.

## 5. Criterios de Aceptación
- [x] `npm test --prefix web` ejecuta las suites en modo no-watch y termina con código 0 y 0 tests omitidos.
- [x] `npm run build --prefix web` sigue terminando con código 0 (sin errores de `tsc -b`).
- [x] CI ejecuta automáticamente los tests de frontend en cada push/PR.
