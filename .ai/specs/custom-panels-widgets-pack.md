# Spec: Pack de Widgets Infraestructura (P3) y Organización Visual MCR (P4)

- **Slug**: `custom-panels-widgets-pack`
- **Estado**: `done`
- **Fecha**: `2026-12-24`

## 1. Objetivo y No-Objetivos
- **Objetivo**: Ampliar `Custom Panels Studio` con los 9 widgets propuestos en los Puntos 3 y 4:
  - **Fase 1 (Organización Visual MCR)**: `GroupFrame`, `SectionHeader`, `ClockWidget`, `NavLinkButton`.
  - **Fase 2 (Salud y Contexto de Señal)**: `HealthHeartbeat`, `SignalPathMini` (reutilizando `traceSignalPath` de Signal Flow).
  - **Fase 3 (Infraestructura, Energía y Red SNMP/MIB)**: `PowerSummary`, `SwitchPortStrip`, `DualAreaChart` (RX vs TX).
- **No-objetivos**: No se añaden nuevos drivers propietarios ni OIDs SNMP literales en C#; todos los widgets consumen `DeviceSummary`, `Parameter`, `Alarm`, `RouterPort`, `Crosspoint` y `Topology` ya existentes.

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | Añadir valores al enum `CustomWidgetType` y propiedades opcionales en `CustomWidgetBinding`/`CustomWidgetDefinition` | Sí (solo BCL) |
| `Broadcast.Contracts` | Sin cambios | Sí |
| `Broadcast.Transports` | Sin cambios | Sí |
| `Broadcast.Protocols` | Sin cambios | Sí |
| `Broadcast.Drivers` | Sin cambios | Sí |
| `Broadcast.Infrastructure` | Sin cambios (`WidgetsJson` serializa los nuevos campos automáticamente) | Sí |
| `Broadcast.Api` | Sin cambios | Sí |
| `profiles/` | Sin cambios | Sí |
| `web/` | Nuevos tipos TS, renderizadores modulares en `web/src/components/panels/`, inspector guiado en `CustomPanelsView.tsx`, callbacks de navegación/topología en `App.tsx`, estilos en `styles.css` | Sí |

## 3. Contratos, DTOs o Esquema Declarativo
- Nuevos `CustomWidgetType`:
  - `GroupFrame`, `SectionHeader`, `ClockWidget`, `NavLinkButton`
  - `HealthHeartbeat`, `SignalPathMini`
  - `PowerSummary`, `SwitchPortStrip`, `DualAreaChart`
- Extensiones opcionales en `CustomWidgetBinding` / `CustomWidgetDefinition`:
  - `secondaryDeviceId`, `secondaryParameterId` (para `DualAreaChart`)
  - `portPrefix`, `portCount`, `criticalPorts` (para `SwitchPortStrip`)
  - `portIndex`, `portDirection` (para `SignalPathMini`)
  - `navTargetView`, `navTargetPanelId`, `navTargetDeviceId` (para `NavLinkButton`)
  - `timezoneMode` (`Local` | `Utc`), `showSeconds`, `showDate` (para `ClockWidget`)
  - `textSize` (`sm` | `md` | `lg` | `xl`), `textAlign` (`left` | `center` | `right`) (para `SectionHeader`)
  - `zIndex` / renderizado de fondo para `GroupFrame` en `Canvas` (`z-index: 0` vs widgets `z-index: 2`).

## 4. Plan TDD (Red → Green → Refactor)
- [ ] **Red**:
  - `CustomPanelTests.cs`: verificar serialización/persistencia en SQLite de los nuevos `CustomWidgetType`.
  - `InfraAndMcrWidgets.test.tsx`: tests unitarios para `GroupFrame`, `SectionHeader`, `ClockWidget`, `NavLinkButton`, `HealthHeartbeat`, `SignalPathMini`, `PowerSummary`, `SwitchPortStrip`, `DualAreaChart`.
- [ ] **Green**:
  - Fase 1: `Broadcast.Core` + `broadcast.ts` + `GroupFrame`, `SectionHeader`, `ClockWidget`, `NavLinkButton` + `z-index` en Canvas + callbacks de navegación en `App.tsx`.
  - Fase 2: `HealthHeartbeat` + `SignalPathMini` (carga perezosa de topología activa si no está en contexto y trazado con `traceSignalPath`).
  - Fase 3: `PowerSummary` (auto-mapeo `ups-rfc1628` + overrides), `SwitchPortStrip` (`ifOperStatus` / rango de puertos / puertos críticos) y `DualAreaChart` (Recharts `AreaChart` RX/TX).
- [ ] **Refactor**:
  - Extraer los renderizadores de widgets pesados a subcomponentes en `web/src/components/panels/widgets/` para mantener `WidgetRegistry.tsx` compacto.
  - Verificar `dotnet build`, `dotnet test`, `npm run build --prefix web` y `npm test --prefix web`.

## 5. Criterios de Aceptación
- [ ] Los 9 widgets se pueden añadir desde la paleta del editor, configurar en el inspector, guardar/cargar en SQLite y exportar/importar en JSON.
- [ ] `GroupFrame` se posiciona detrás del resto de widgets en `Canvas` sin bloquear clics interiores.
- [ ] `NavLinkButton` navega a otro panel personalizado, a `Operaciones` (equipo) o a `Signal Flow`.
- [ ] `SignalPathMini` muestra la cadena real trazada desde `Signal Flow` para un puerto/equipo dado.
- [ ] `PowerSummary`, `SwitchPortStrip` y `DualAreaChart` muestran datos en vivo de equipos SNMP/simulados.
- [ ] `dotnet build`, `dotnet test`, `npm run build --prefix web` y `npm test --prefix web` finalizan con salida 0.
