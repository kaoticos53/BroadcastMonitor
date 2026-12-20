# Sesión 2026-12-20 — Commit Fase 3 y Fase 4 (NMOS WebSocket IS-04 + disconnect IS-05)

## Objetivo
Hacer commit de la Fase 3 (`73ddc43`) e implementar la Fase 4: desconexión explícita IS-05 y suscripciones WebSocket IS-04 v1.3 en `NmosRouterDriver` con fallback automático a polling, sin tocar `Broadcast.Api` ni `web/`.

## Cambios clave
- **Git**: Fase 3 confirmada en `master` (`73ddc43`).
- **Spec SDD**: `.ai/specs/phase4-nmos-advanced.md` (`done`).
- **`Broadcast.Contracts`**: `PostAsync` en `IHttpRestTransport.cs`; nuevo `IWebSocketClient.cs`.
- **`Broadcast.Transports`**: `WebSocketClientFactory.cs` (`ClientWebSocket` con timeout y ensamblado multi-frame UTF-8).
- **`Broadcast.Protocols`**: modelos de suscripción y *grains* en `NmosModels.cs`; `CreateDisconnectRequest`, `SerializeSubscriptionRequest`, `DeserializeSubscriptionResponse`, `DeserializeGrainEnvelope` y `DeserializeElement<T>` en `NmosJsonCodec.cs`.
- **`Broadcast.Drivers`**: `NmosRouterDriver.cs` añade `DisconnectReceiverAsync`, comando `"disconnect"`, `IsWebSocketActive`, suscripciones WS (`/devices`, `/senders`, `/receivers`) con fallback automático a polling y refactor de `RebuildInventoryLocked`.
- **`Broadcast.Infrastructure`**: `DriverFactory.cs` lee `"enableWebSocket"` (default `true`) e inyecta `WebSocketClientFactory`.
- **Docs**: `docs/DRIVERS_BACKLOG.md` actualizado para `nmos-is04-is05`.
- **Tests**: `NmosJsonCodecTests.cs` (+2 tests) y `NmosAdvancedTests.cs` (3 tests).

## Decisiones
- Mantenidos **0 cambios** en `Broadcast.Api` y `web/`.
- Registrado **ADR-18** en `.ai/MEMORY.md`.

## Verificación
- **Build .NET**: `dotnet build BroadcastMonitor.sln` → **0 advertencias, 0 errores**.
- **Tests .NET**: `dotnet test BroadcastMonitor.sln --no-build` → **127 superadas, 0 fallidas, 0 omitidas** (4 s).
- **Auditoría**: 0 cambios en `Broadcast.Api`/`web/`; `Broadcast.Drivers.csproj` sin referencia a `Broadcast.Transports`.

## Siguiente paso
Confirmar commit de la Fase 4 y continuar con **Fase 5** (Auth/RBAC + `AuditLog`) o **Fase 6** (CI GitHub Actions + perfiles SNMP).
