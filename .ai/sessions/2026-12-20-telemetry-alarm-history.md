# Sesión 2026-12-20 — Histórico de Telemetría y Alarmas + Gráficas Recharts

- **Objetivo**: Persistir muestras numéricas (`TelemetrySamples`) y transiciones de alarmas (`AlarmHistory`) en SQLite mediante batching no bloqueante, añadir limpieza automática por retención (30 días por defecto), exponer endpoints de consulta y renderizar gráficas en tiempo real (`recharts`) + pestaña de log histórico de alarmas en `web/`.
- **Spec**: `.ai/specs/telemetry-alarm-history.md` (`done`).

## Cambios Clave
- `Broadcast.Core`: `TelemetrySample`, `AlarmHistoryEntry`.
- `Broadcast.Contracts`: `AlarmAcknowledgedEvent`, `ITelemetryHistoryRepository`, `IAlarmHistoryRepository`.
- `Broadcast.Infrastructure`: `TelemetrySampleEntity`, `AlarmHistoryEntity`, `AppDbContext`, `SqliteTelemetryHistoryRepository`, `SqliteAlarmHistoryRepository`, `TelemetryRecorderOptions`, `TelemetryRecorderService`, `RetentionOptions`, `RetentionCleanupResult`, `RetentionCleanupService`. Paquete `Microsoft.Extensions.Hosting.Abstractions` (`10.0.*`).
- `Broadcast.Api`: `appsettings.json` (`Retention:Days = 30`, `TelemetryRecorder`), DI y `CREATE TABLE IF NOT EXISTS` en `Program.cs`, `GET /api/devices/{deviceId}/history`, `GET /api/alarms/history` y publicación de `AlarmAcknowledgedEvent` en `AcknowledgeAlarmAsync`.
- `web/`: instalado `recharts`, actualizados `types/broadcast.ts`, `services/apiClient.ts`, `App.tsx`, `styles.css`, y creado `components/DeviceDetailPanel.tsx` (`15m`/`1h`/`24h` + pestaña `Alarm History`).
- `tests/Broadcast.Tests`: `Fakes/FixedTimeProvider.cs` y `TelemetryAndAlarmHistoryTests.cs` (5 tests: recorder batching/filtrado, query telemetría, query alarmas/límite, retención 30d, integración HTTP `/history` y validaciones 400).

## Decisiones y Fixes
- **ADR-09**: `TelemetryRecorderService` usa un `Channel` acotado (`DropOldest`) para no bloquear `IEventBus`; `AcknowledgeAlarmAsync` publica `AlarmAcknowledgedEvent` sin duplicar broadcast SignalR.
- Suscripción síncrona a `IEventBus.SubscribeAllAsync` en `TelemetryRecorderService.StartAsync` y liberación con `Interlocked.Exchange` en `StopAsync` (evita pérdida de eventos al arrancar y carreras al detener).

## Verificación
- `dotnet build BroadcastMonitor.sln`: **0 advertencias, 0 errores**.
- `dotnet test BroadcastMonitor.sln --no-build`: **74/74 superadas** (0 fallidas, 0 omitidas).
- `npm run build --prefix web`: **exit 0** (`tsc -b && vite build`).
- Auditoría: **0** OIDs literales `1.3.6.1` en `.cs`; **0** sockets/`ITransport` en `Broadcast.Api`.

## Siguiente Paso
- Hacer commit de los cambios cuando el usuario lo confirme.
