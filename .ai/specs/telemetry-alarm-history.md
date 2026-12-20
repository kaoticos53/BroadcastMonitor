# Spec: Almacenamiento Histórico de Telemetría y Alarmas + Gráficas Recharts

- **Slug**: `telemetry-alarm-history`
- **Estado**: `done`
- **Fecha**: `2026-12-20`

## 1. Objetivo y No-Objetivos
- **Objetivo**: Persistir en SQLite las muestras numéricas de telemetría (`TelemetrySamples`) y las transiciones del ciclo de vida de alarmas (`AlarmHistory`) mediante escritura en lote no bloqueante desde `IEventBus`, con limpieza automática por retención configurable en `appsettings.json` (por defecto 30 días), endpoints HTTP de consulta y vista de detalle del dispositivo en `web/` con gráficas de línea en tiempo real (`recharts`) y pestaña de log histórico de alarmas.
- **No-objetivos**: No incluye agregaciones/downsampling (TSDB externa), exportación CSV, ni modificaciones a `Broadcast.Transports`, `Broadcast.Protocols` o `Broadcast.Drivers`.

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | Records inmutables `TelemetrySample` y `AlarmHistoryEntry`. | Sí (cero dependencias) |
| `Broadcast.Contracts` | `AlarmAcknowledgedEvent`, `ITelemetryHistoryRepository`, `IAlarmHistoryRepository`. | Sí (solo `Broadcast.Core`) |
| `Broadcast.Transports` | Ninguno. | N/A |
| `Broadcast.Protocols` | Ninguno. | N/A |
| `Broadcast.Drivers` | Ninguno. | N/A |
| `Broadcast.Infrastructure` | `TelemetrySampleEntity`, `AlarmHistoryEntity`, `AppDbContext`, `SqliteTelemetryHistoryRepository`, `SqliteAlarmHistoryRepository`, `TelemetryRecorderOptions`, `TelemetryRecorderService`, `RetentionOptions`, `RetentionCleanupResult`, `RetentionCleanupService`. Paquete `Microsoft.Extensions.Hosting.Abstractions` (`10.0.*`). | Sí |
| `Broadcast.Api` | `appsettings.json`, registro DI e inicialización idempotente de tablas SQLite en `Program.cs`, `GET /api/devices/{deviceId}/history`, `GET /api/alarms/history` y publicación de `AlarmAcknowledgedEvent` en `AcknowledgeAlarmAsync`. | Sí (cero sockets / `ITransport`) |
| `profiles/` | Ninguno. | N/A |
| `web/` | Dependencia `recharts`, tipos y métodos en `apiClient.ts`, componente `DeviceDetailPanel.tsx` (gráficas `15m`/`1h`/`24h` + pestaña `Alarm History`), integración en `App.tsx` y estilos en `styles.css`. | Sí |

## 3. Contratos, DTOs o Esquema Declarativo
- **Tabla `TelemetrySamples`**: `Id` (PK autoincrement), `DeviceId`, `ParameterId`, `NumericValue` (`REAL`), `Timestamp` (`INTEGER` vía `DateTimeOffsetToBinaryConverter`). Índices `(DeviceId, ParameterId, Timestamp)` y `(Timestamp)`.
- **Tabla `AlarmHistory`**: `Id` (PK autoincrement), `AlarmId`, `DeviceId`, `Severity` (`int`), `State` (`int`), `Message`, `RaisedAt`, `AckedAt` (nullable), `ClearedAt` (nullable) con `DateTimeOffsetToBinaryConverter`. Índices `(DeviceId, RaisedAt)`, `(RaisedAt)` y `(AlarmId)`.
- **Configuración (`appsettings.json`)**:
  - `Retention:Days` (default `30`), `Retention:CleanupInterval` (default `01:00:00`).
  - `TelemetryRecorder:MaxBatchSize` (default `50`), `TelemetryRecorder:FlushInterval` (default `00:00:01`), `TelemetryRecorder:BufferCapacity` (default `4096`).
- **Endpoints HTTP**:
  - `GET /api/devices/{deviceId}/history?parameterId=...&from=...&to=...` → `TelemetrySample[]` (400 si `from > to`).
  - `GET /api/alarms/history?deviceId=...&limit=100` → `AlarmHistoryEntry[]` (400 si `limit <= 0`, clamp a `1000`).
- **Confirmación de reglas**: sin `IDevice` monolítica, sin OIDs SNMP literales en `.cs`, sin sockets ni `ITransport` en `Broadcast.Api`.

## 4. Plan TDD (Red → Green → Refactor)
- [x] **Red**: `TelemetryAndAlarmHistoryTests` (batching no bloqueante + filtrado numérico, consultas de repositorios, retención con `FixedTimeProvider`, integración HTTP `/history` y validación de parámetros).
- [x] **Green**: Implementar `Core` → `Contracts` → `Infrastructure` → `Api` → `web/`.
- [x] **Refactor**: 0 warnings, verificar `dotnet build`, `dotnet test` y `npm run build --prefix web`.

## 5. Criterios de Aceptación
- [x] `TelemetryRecorderService` persiste en lote muestras numéricas válidas finitas y transiciones `Active`/`Acked`/`Cleared` sin bloquear `IEventBus`.
- [x] `RetentionCleanupService` elimina muestras e historial de alarmas más antiguos que `Retention:Days` (default 30).
- [x] `GET /api/devices/{id}/history` y `GET /api/alarms/history` devuelven resultados filtrados y validan parámetros.
- [x] La UI en `web/` muestra gráficas `recharts` en tiempo real (`15m`, `1h`, `24h`) y pestaña de log histórico de alarmas.
- [x] `dotnet build`, `dotnet test` y `npm run build --prefix web` terminan con código 0.
