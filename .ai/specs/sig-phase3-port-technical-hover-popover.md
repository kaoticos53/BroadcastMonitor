# Spec: Popover Técnico Flotante en Hover (`PortSignalTooltip`)

- **Slug**: `sig-phase3-port-technical-hover-popover`
- **Estado**: `draft`
- **Fecha**: `2026-12-23`

## 1. Objetivo y No-Objetivos
- **Objetivo**:
  - Mostrar al pasar el ratón por encima de cualquier entrada o salida en **Signal Flow Topology** y **Router Matrix Control** una tarjeta flotante técnica con información real obtenida por SNMP, drivers nativos y trazado de señal (**SIG-1** + **SIG-2**).
  - Evitar parpadeos y tráfico innecesario en matrices grandes (40×40–120×120) mediante *debounce* de `250 ms`, gracia de cierre de `150 ms`, caché en memoria con TTL de `2 s` invalidada por SignalR y cancelación `AbortController` al retirar el ratón.
  - Permitir fijar (*Pin in Inspector*) el diagnóstico completo en `TopologyInspector` con un clic desde el popover.
- **No-objetivos**:
  - Activar popovers en `kioskMode` (MCR Wall) o mientras el usuario arrastra nodos/conexiones.
  - Mostrar el popover sobre cada una de las 1.600 celdas de la matriz XY (en la matriz XY se activa al pasar el ratón por las **cabeceras de entrada/salida**; las celdas conservan el readout instantáneo de 1 línea sin peticiones HTTP).

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | Sin cambios. | N/A |
| `Broadcast.Contracts` | Sin cambios. | N/A |
| `Broadcast.Transports` | Sin cambios. | N/A |
| `Broadcast.Protocols` | Sin cambios. | N/A |
| `Broadcast.Drivers` | Sin cambios. | N/A |
| `Broadcast.Infrastructure` | Sin cambios. | N/A |
| `Broadcast.Api` | Sin cambios (consume `GET /api/topology/{topologyId}/port-telemetry` de **SIG-2**). | N/A |
| `profiles/` | Sin cambios. | N/A |
| `web/` | Tipos TS (`types/broadcast.ts`), `apiClient.getPortTelemetry`, hook `hooks/usePortTelemetryHover.ts`, componente `components/PortSignalTooltip.tsx`, estilos en `styles.css` e integración en `TopologyView.tsx` y `RouterMatrixPanel.tsx`. | Sí |

## 3. Contratos, DTOs o Esquema Declarativo

### `web/src/types/broadcast.ts` & `web/src/services/apiClient.ts`
- Interfaces espejo de **SIG-1** y **SIG-2**: `PortLabelMode`, `PortLabelConfig`, `ResolvedPortLabel`, `PortTechnicalMetric`, `PortTechnicalSnapshot`.
- `apiClient.getPortTelemetry(topologyId, query, signal?: AbortSignal): Promise<PortTechnicalSnapshot>`.

### `web/src/hooks/usePortTelemetryHover.ts`
- Estado y controladores:
  - `openDelayMs = 250` (debounce antes de llamar a la API).
  - `closeGraceMs = 150` (permite mover el cursor al popover para pulsar *Pin in Inspector* sin cerrarlo).
  - `cacheTtlMs = 2000` (clave `${topologyId}:${nodeId}:${direction}:${level}:${portIndex}`).
  - Invalidación de caché (contador `cacheVersion` o callback `invalidateCache()`) cuando llegan eventos SignalR `CrosspointChanged`, `SignalEssenceChanged`, `PortLabelChanged` o `ParameterChanged`.
  - `AbortController` para cancelar cualquier `fetch` en vuelo al salir del puerto o desmontar.
  - Cierre inmediato con tecla `Escape`.

### `web/src/components/PortSignalTooltip.tsx`
- Renderiza un popover `position: fixed` con *clamping* al viewport (`role="tooltip"` / accesible por `aria-live="polite"`):
  1. **Cabecera**: `EffectiveLabel` (y subtexto `Fixed: <FixedLabel>` si difiere), pill de presencia (`LIVE` / `BARS` / `BLACK` / `LOS` / `DEGRADED`) y conector físico (`BNC`, `OPT`, `DB9`).
  2. **Ruta trazada**: cadena compacta de saltos (`CAM 3 → VH-A Out 12 → MVIEW In 4`) y aviso destacado si `isImpacted` (`impactReason`).
  3. **Esencia de señal** (`SignalEssence`): formato de vídeo (`1080p50` / `2160p50`), medio (`12G-SDI`), audio (`8ch · -18.2 dBFS`), `Sync Lock` y estado `Tally`.
  4. **Métricas SNMP / Driver** agrupadas por `category` (`Optical`, `Signal`, `Network`, `Transport`, `Hardware`). Cada métrica con `isInheritedFromUpstream === true` muestra badge discreto `via <sourceDeviceId>`.
  5. **Alarmas activas** (si existen) con badge de severidad.
  6. **Acción rápida**: botón *Pin in Inspector* (en `TopologyView`) que abre el `TopologyInspector` fijado en ese puerto y ejecuta *Signal Probe*.

### Integración UI
- **`TopologyView.tsx`**:
  - Conecta `onMouseEnter` / `onMouseLeave` en cada `.flow-port-cell` (solo si `!kioskMode` y no hay drag en curso).
  - Mantiene intactos los eventos de clic, menú contextual RBAC y handles de conexión.
- **`RouterMatrixPanel.tsx`**:
  - Prop opcional `topologyId?: string` (cuando el router pertenece a la topología activa).
  - Conecta `usePortTelemetryHover` en `.xy-col-header` y `.xy-row-header` en los 3 modos (`Mnemonic`, `Traced`, `#`), manteniendo intacto el rendimiento de `XyMatrixGrid` (`memo`).

## 4. Plan TDD (Red → Green → Refactor)
- [ ] **Red**:
  - `web/src/components/PortSignalTooltip.test.tsx` (Vitest + fake timers):
    - No dispara `fetch` antes de `250 ms` y cancela con `0` llamadas si `mouseLeave` ocurre a los `100 ms`.
    - Renderiza `EffectiveLabel`, conector (`BNC`/`OPT`/`DB9`), ruta trazada, métricas locales y badge `via <sourceDeviceId>` para métricas SNMP heredadas.
    - Reutiliza caché TTL (`2 s`) en segundo hover sin volver a llamar a la API e invalida al cambiar `cacheVersion`.
    - Se cierra al pulsar `Escape`.
  - Ampliar `web/src/components/RouterMatrixPanel.test.tsx`:
    - Hacer hover sobre cabecera de entrada/salida durante `>= 250 ms` dispara la consulta y muestra el popover técnico sin interferir con el clic de enrutado.
- [ ] **Green**: implementar tipos, `apiClient`, hook, `PortSignalTooltip`, CSS e integración en `TopologyView` y `RouterMatrixPanel`.
- [ ] **Refactor**: mantener el bundle principal ligero (`React.lazy` si `PortSignalTooltip` creciera, verificando `0` chunks > 500 kB en `vite build`).

## 5. Criterios de Aceptación
- [ ] Pasar el ratón `>= 250 ms` sobre cualquier entrada o salida en **Signal Flow** o cabeceras de **Router Matrix Control** muestra el popover técnico con datos SNMP/driver propios o heredados.
- [ ] Mover el ratón rápidamente sobre una matriz 40×40 no dispara ráfagas de peticiones HTTP ni degradación de FPS.
- [ ] El popover nunca se recorta fuera del viewport, se oculta con `Escape` y no aparece en `kioskMode`.
- [ ] `npm test --prefix web` y `npm run build --prefix web` finalizan con código `0` y sin warnings de chunks > 500 kB.
