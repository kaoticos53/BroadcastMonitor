# Sesión 2026-12-22 — Commit B2 + Fase B3 (Notificaciones, Correlación y Anti-Flapping)

## Objetivo
1. Commitear atómicamente la **Fase B2** (`proto-phase2-snmp-traps-and-ember`) en `master`.
2. Implementar la **Fase B3** (`proto-phase3-alarm-notifications-correlation`): despacho saliente (Webhook/Slack/Teams/Discord/Syslog RFC 5424) con correlación por causa raíz, anti-flapping y masking de secretos.

## Cambios Clave
- **Commits de Fase B2**:
  - `05f209d` `feat(protocols): add declarative SNMPv2c trap reception and Ember+ S101/Glow base (B2)`
  - `715dd54` `docs(specs): record B2 completion and session memory`
- **Fase B3**:
  - `src/Broadcast.Core/Notifications.cs` (`NotificationChannelKind`, `NotificationChannelConfig`, `AlarmCorrelationDecision`, `NotificationSecretMasker`, `AlarmCorrelationPolicy`).
  - `src/Broadcast.Contracts/{Persistence/INotificationChannelRepository.cs,INotificationSender.cs,INotificationDispatcher.cs}`.
  - `src/Broadcast.Infrastructure/Persistence/{NotificationChannelEntity.cs,SqliteNotificationChannelRepository.cs,AppDbContext.cs}`.
  - `src/Broadcast.Infrastructure/Notifications/{NotificationPayloadFormatter.cs,DefaultNotificationSender.cs,NotificationDispatcherService.cs}`.
  - `src/Broadcast.Api/{Models/ApiDtos.cs,Endpoints/NotificationEndpoints.cs,Program.cs}`.
  - `tests/Broadcast.Tests/NotificationsTests.cs` (6 tests: correlación raíz, anti-flapping/ranking, formateadores JSON+RFC5424, masking, dispatcher con fake sender, API/RBAC Admin/masking/preservación/AuditLogs).
  - `web/src/{types/broadcast.ts,services/apiClient.ts,components/NotificationsPanel.tsx,App.tsx,styles.css}`.

## Decisiones
- Ranking explícito en `AlarmCorrelationPolicy` (`Ok=0, Unknown=1, Warning=2, Critical=3`) para evitar que `Unknown (3)` supere a `Critical (2)`.
- Exclusión de `alarm.DeviceId` del diccionario pasado a `SignalPathTracer.ComputeDownstreamImpact` para detectar únicamente causas raíz aguas arriba.
- Sin cambios en `Broadcast.Transports`, `Broadcast.Protocols` ni `Broadcast.Drivers`.

## Verificación
- `dotnet build -c Release BroadcastMonitor.sln`: **0 advertencias, 0 errores**.
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: **228/228 superadas** (0 fallidas, 0 omitidas).
- `npm run build --prefix web`: **exit 0**.
- Auditoría `AGENTS.md`: `OIDs=0 ApiSockets=0`.

## Siguiente Paso
- Hacer commit de **Fase B3** o continuar con **Track C** (`C1`, `C2`) o **Track D** (`D1`, `D2`).
