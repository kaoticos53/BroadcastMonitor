# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-22
- **Rama / HEAD base**: `master` (`715dd54` — **Tracks A y B1–B2** commiteados; **Fase B3 Notificaciones & Correlación** completa y verificada, pendiente de commit)
- **Estado general**: **Track A completo (A1–A3)**, **Track B completo (B1–B3)**, **VH-1..VH-3**, **Studio Lab (1–4)** y **Signal Flow Topology** están **completos y verificados**.

## Última Verificación Conocida
- `dotnet build -c Release BroadcastMonitor.sln`: **0 advertencias, 0 errores** (9 proyectos). *Nota: `bin/Debug` bloqueado por instancia externa de `Broadcast.Api`.*
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: **228/228 superadas** (0 fallidas, 0 omitidas).
- `npm run build --prefix web`: **exit 0** (`tsc -b && vite build`).
- Auditoría `AGENTS.md`: **0** OIDs SNMP literales (`1.3.6.1`) en `src/**/*.cs`, **0** sockets/`ITransport` en `src/Broadcast.Api/**/*.cs`.

## Capacidades Implementadas Recientemente
- **B3 (Notificaciones de Alarmas, Correlación Raíz y Anti-Flapping)**:
  - `Broadcast.Core/Notifications.cs`: `NotificationChannelKind`, `NotificationChannelConfig`, `AlarmCorrelationDecision`, `NotificationSecretMasker` y `AlarmCorrelationPolicy` (ranking explícito `Ok=0 < Unknown=1 < Warning=2 < Critical=3`, supresión aguas abajo excluyendo `alarm.DeviceId` y cooldown por `channelId:deviceId:alarmCode`).
  - `Broadcast.Contracts`: `INotificationChannelRepository`, `INotificationSender`, `INotificationDispatcher`.
  - `Broadcast.Infrastructure`: `NotificationChannelEntity`, `SqliteNotificationChannelRepository`, `NotificationPayloadFormatter` (Webhook/Slack/Teams/Discord/Syslog RFC 5424), `DefaultNotificationSender` (reutiliza `HttpRestTransport` y `UdpTransport`), `NotificationDispatcherService` (`StartAsync` síncrono sobre `IEventBus`).
  - `Broadcast.Api`: `NotificationEndpoints` (`/api/notifications/channels*`, RBAC solo `Admin`, masking en `GET`, preservación de secreto en `PUT` con placeholder, `AuditLogs`: `NOTIFICATION_CHANNEL_{CREATE,UPDATE,DELETE,TEST}`).
  - `web/`: pestaña `Notifications` (`NotificationsPanel.tsx` CRUD Admin + botón `Send Test`).
- **Stack previo**: B2 (SNMPv2c Traps + Ember+ S101/Glow), B1 (HyperDeck TCP `9993`), A1–A3, VH-1..VH-3, SW-P-08, TSL UMD v3.1/v5.0, AMWA NMOS IS-04/05, `Virtual Studio`, `Signal Probe`, `Studio Lab`, 22 fichas de catálogo y 5 perfiles SNMP.

## Próximos Pasos Candidatos
1. Hacer commit atómico de **Fase B3** (`proto-phase3-alarm-notifications-correlation`).
2. Continuar con **Track C** (**C1 MCR Wall / Kiosk**, **C2 Menú contextual Signal Flow**) o **Track D** (**D1 Vitest**, **D2 Code-Splitting**).
