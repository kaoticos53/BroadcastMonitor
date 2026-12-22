# Spec: Fase B3 — Notificaciones de Alarmas, Correlación Raíz y Anti-Flapping

- **Slug**: `proto-phase3-alarm-notifications-correlation`
- **Estado**: `draft`
- **Fecha**: `2026-12-22`
- **Roadmap**: [evolution-roadmap.md](evolution-roadmap.md)

## 1. Objetivo y No-Objetivos
- **Objetivo**: Suprimir tormentas de alarmas secundarias correlacionando contra `SignalPathTracer.ComputeDownstreamImpact`, aplicar ventana anti-flapping (*cooldown*) y despachar notificaciones salientes (Webhook JSON, Slack, Teams, Discord y Syslog RFC 5424) sin acoplar `Broadcast.Api` a sockets.
- **No-objetivos**: No incluye envío SMTP/SMS en esta fase ni gestión de guardias/escalados on-call.

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | `NotificationChannelKind` (`WebhookGeneric`, `Slack`, `Teams`, `Discord`, `SyslogUdp`), `NotificationChannelConfig`, `AlarmCorrelationDecision` y política pura `AlarmCorrelationPolicy`. | Sí (cero dependencias externas) |
| `Broadcast.Contracts` | `INotificationChannelRepository` y `INotificationTransport` (o reutilización de `IHttpRestTransport` + `ITransport` UDP). | Sí (solo `Broadcast.Core`) |
| `Broadcast.Transports` | Ninguno (reutiliza `HttpRestTransport` y `UdpTransport`). | N/A |
| `Broadcast.Protocols` | Formateador puro de Syslog RFC 5424 (opcional en `Infrastructure` si es solo texto de transporte). | Sí |
| `Broadcast.Drivers` | Ninguno. | N/A |
| `Broadcast.Infrastructure` | `NotificationChannelEntity`, `SqliteNotificationChannelRepository`, `NotificationDispatcherService` (`BackgroundService` suscrito a `IEventBus`, con `TimeProvider` inyectable) y formateadores de payload Slack/Teams/Discord/Generic/Syslog. | Sí |
| `Broadcast.Api` | `GET/POST/PUT/DELETE /api/notifications/channels`, `POST /api/notifications/channels/{id}/test` (`Admin`, `AuditLogs`: `NOTIFICATION_CHANNEL_TEST`), `CREATE TABLE IF NOT EXISTS` en `Program.cs`. | Sí (cero sockets / `ITransport`) |
| `profiles/` | Ninguno. | N/A |
| `web/` | Nuevo `NotificationsPanel.tsx` (CRUD de canales, filtro mínimo de severidad, toggle de supresión por causa raíz, *cooldown* y botón *Send Test*). | Sí |

## 3. Contratos, DTOs o Esquema Declarativo
- **`NotificationChannelConfig`**: `{ id, name, kind, targetUrlOrHost, port?, minSeverity, suppressDownstream, cooldownSeconds, enabled }`.
- **Seguridad**: ocultar o enmascarar tokens/query secrets en `GET /api/notifications/channels` y prohibir logging en claro de webhook URLs completas.
- **Confirmación de reglas**: sin `IDevice` monolítica, sin OIDs SNMP literales en `.cs`, sin sockets en `Broadcast.Api`.

## 4. Plan TDD (Red → Green → Refactor)
- [ ] **Red**:
  - `AlarmCorrelationPolicyTests` (puro): caída de UPS raíz suprime alarmas derivadas aguas abajo; 5 transiciones rápidas (*flapping*) en 10 s con `cooldown = 30 s` emiten 1 sola notificación.
  - `NotificationFormatterTests` (puro): JSON válido para Slack/Teams/Discord/Generic y línea Syslog RFC 5424 conforme.
  - `NotificationDispatcherServiceTests` (fake `IHttpRestTransport` + `FakeTimeProvider`): verificación de filtrado por severidad, supresión y envío real de *test*.
  - `NotificationsApiTests`: CRUD, masking de secretos, RBAC solo `Admin` y `AuditLogs`.
- [ ] **Green**: implementar `Core` → `Contracts` → `Infrastructure` → `Api` → `web/`.
- [ ] **Refactor**: 0 warnings; ejecutar `dotnet build`, `dotnet test` y `npm run build --prefix web`.

## 5. Criterios de Aceptación
- [ ] Una caída de nodo raíz no genera tormenta de notificaciones para equipos aguas abajo cuando `suppressDownstream = true`.
- [ ] El anti-flapping limita envíos repetidos según `cooldownSeconds`.
- [ ] Los secretos de webhook no se exponen en respuestas `GET` ni en logs.
- [ ] `dotnet build`, `dotnet test` y `npm run build --prefix web` terminan con código 0.
