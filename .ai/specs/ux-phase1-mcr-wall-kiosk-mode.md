# Spec: Fase C1 — Modo *MCR Wall / Kiosk* y Disponibilidad SLA

- **Slug**: `ux-phase1-mcr-wall-kiosk-mode`
- **Estado**: `done`
- **Fecha**: `2026-12-22`
- **Roadmap**: [evolution-roadmap.md](evolution-roadmap.md)

## 1. Objetivo y No-Objetivos
- **Objetivo**: Añadir una vista de sala de control a pantalla completa (**MCR Wall / Kiosk**) estrictamente de solo lectura, diseñada para monitores de pared: combina `Signal Flow`, `Multiviewer Wall`, ticker inferior de alarmas críticas activas y tarjetas de disponibilidad/SLA (uptime % 24h) calculadas desde el histórico de alarmas.
- **No-objetivos**: No permite editar topologías, renombrar etiquetas ni ejecutar rutas desde el modo Kiosk.

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | `DeviceAvailabilitySummary` (`DeviceId`, `UptimePercent`, `DowntimeSeconds`, `CriticalAlarmCount`). | Sí (cero dependencias externas) |
| `Broadcast.Contracts` | Ninguno (reutiliza `IAlarmHistoryRepository`, `IDeviceRegistry`). | N/A |
| `Broadcast.Transports` | Ninguno. | N/A |
| `Broadcast.Protocols` | Ninguno. | N/A |
| `Broadcast.Drivers` | Ninguno. | N/A |
| `Broadcast.Infrastructure` | Ninguno (o calculador puro en `Core` invocado por API). | N/A |
| `Broadcast.Api` | `GET /api/metrics/availability?window=24h` (`Viewer`), calculando uptime % desde `IAlarmHistoryRepository` + estado actual de `IDeviceRegistry`. | Sí (cero sockets / `ITransport`) |
| `profiles/` | Ninguno. | N/A |
| `web/` | Nuevo `McrWallView.tsx`, presets (`Split Flow + MV`, `Full Topology`, `Alarms + MV`), soporte `Fullscreen API`, auto-ocultado de barra tras inactividad, atajo de teclado `F` y botón `MCR Wall` en `StatusBar.tsx`/`App.tsx`. | Sí |

## 3. Contratos, DTOs o Esquema Declarativo
- **`GET /api/metrics/availability?window=24h`** (`Viewer`):
  - Parámetros: `window` (`1h` | `24h` | `7d`, default `24h`).
  - Respuesta: `{ window, generatedAt, devices: DeviceAvailabilitySummary[], overallUptimePercent }`.
- **Confirmación de reglas**: sin `IDevice` monolítica, sin OIDs SNMP literales en `.cs`, sin sockets en `Broadcast.Api`.

## 4. Plan TDD (Red → Green → Refactor)
- [x] **Red**:
  - `AvailabilityMetricsTests` (puro + API): dispositivo sin alarmas críticas = `100 %`; alarma crítica de 60 min en ventana `24h` = `95.83 %` (±0.05); intervalos solapados se fusionan sin restar doble; multi-fila `AlarmId` y clipping `1h`/`7d`.
- [x] **Green**: implementado `Core` → `Api` → `web/`.
- [x] **Refactor**: 0 warnings; `dotnet build -c Release` (0W/0E), `dotnet test -c Release --no-build` (**234/234**), `npm run build --prefix web` (exit 0).

## 5. Criterios de Aceptación
- [x] `McrWallView` funciona a pantalla completa sin controles de edición y oculta automáticamente la barra tras inactividad.
- [x] El cálculo de disponibilidad SLA no cuenta doble cuando dos alarmas críticas se solapan.
- [x] El ticker muestra en vivo alarmas críticas/warning vía SignalR y las tarjetas reflejan `overallUptimePercent`.
- [x] `dotnet build`, `dotnet test` y `npm run build --prefix web` terminan con código 0.
