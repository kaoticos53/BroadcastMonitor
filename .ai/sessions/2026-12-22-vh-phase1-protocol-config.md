# Sesión 2026-12-22 — Fase VH-1: Protocolo Videohub v2.8, `IRouterConfigurationControl`, Simulador y API

## Objetivo
Implementar la especificación `.ai/specs/vh-phase1-protocol-config-and-simulator.md` siguiendo SDD + TDD (Red → Green → Refactor) sin tocar `web/` ni `Broadcast.Transports`.

## Cambios Clave
- **`Broadcast.Core`**: creado `src/Broadcast.Core/RouterConfiguration.cs` (`RouterLockOwnership`, `SerialPortDirection`, `PortHardwareStatus`, `RouterConfigurationSnapshot`); añadido `LockOwnership` opcional en `Crosspoint.cs` y `RouterPort.cs`.
- **`Broadcast.Contracts`**: creados `IRouterConfigurationControl.cs` y `Events/RouterConfigurationChangedEvent.cs` (`OccurredAt`); añadido `GetRouterConfiguration` en `IMonitoringStateStore.cs`.
- **`Broadcast.Protocols`**: ampliados `VideohubModels.cs` y `VideohubCodec.cs` con `VideohubProtocolPreambleMessage`, `VideohubEndPreludeMessage`, `VideohubConfigurationMessage` (`Take Mode` global/por salida + atributos) y `VideohubSerialDirectionsMessage` (`control`/`slave`/`auto`).
- **`Broadcast.Drivers`**: `VideohubDriver.cs` ahora implementa `IRouterConfigurationControl` e `ITelemetryProvider`; procesa prelude/config/serial-directions/status/labels (`RouterInventoryChangedEvent`), distingue locks `U`/`O`/`L`/`F`, valida `\r`/`\n` en etiquetas y publica `RouterConfigurationChangedEvent` y `ParameterChangedEvent` (`model_name`, `protocol_version`, `take_mode`, `locked_outputs`).
- **`Broadcast.Infrastructure`**: `InMemoryDeviceRegistry.ResolveCapabilities` añade `"RouterConfigurationControl"`; `InMemoryMonitoringStateStore` almacena `RouterConfigurationSnapshot`.
- **`Broadcast.Api`**: evento SignalR `RouterConfigurationChanged` (`MonitoringHub`, `EventBusBridgeService`), DTOs (`SetPortLabelRequest`, `SetTakeModeRequest`, `SetSerialDirectionRequest`) y endpoints en `MonitoringEndpoints.cs` (`GET /router-config`, `PUT /ports/label`, `PUT /router-config/take-mode`, `PUT /router-config/serial-direction`) con RBAC y `AuditLogs` (`ROUTER_LABEL_SET`, `ROUTER_CONFIG_SET`).
- **`tools/Broadcast.Simulators`**: ampliado `VideohubProfileOptions` (`TakeMode`, `OutputStatuses`, `SerialPortDirections`); `VideohubTcpSimulator` actualizado a handshake v2.8 completo (`PROTOCOL PREAMBLE 2.8`, `CONFIGURATION`, `Monitoring`/`Serial`, `SERIAL PORT DIRECTIONS`, `VIDEO INPUT/OUTPUT STATUS`, `END PRELUDE`) y semántica multi-cliente de locks (`O` dueño vs `L` otros, `NAK` en unlock ajeno, `F` force unlock).
- **`tests/Broadcast.Tests`**: ampliado `VideohubCodecTests.cs`; creado `VideohubConfigurationTests.cs` (ISP, `FakeTransport`, TCP real multi-cliente y API + SignalR + RBAC + `AuditLogs`); actualizadas aserciones de capacidades de `VideohubDriver` en `VideohubDriverTests.cs`, `ApiIntegrationTests.cs` (línea 104) y `DriverFactoryTests.cs`.

## Decisiones
- `IDomainEvent` usa `OccurredAt` (no `Timestamp`).
- Se mantuvo compatibilidad total de constructores en `Crosspoint`, `RouterPort` y `VideohubTcpSimulator`.
- Se compiló y probó con `-c Release` porque una instancia externa de `Broadcast.Api` bloqueaba `bin/Debug`.

## Verificación
- TDD **Red**: `dotnet test -c Release --filter "VideohubCodecTests|VideohubConfigurationTests"` → exit 1 (tipos/miembros ausentes).
- `dotnet build -c Release BroadcastMonitor.sln`: **0 advertencias, 0 errores**.
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: **176/176 superadas, 0 fallidas, 0 omitidas**.
- Auditoría `AGENTS.md`: `OIDs=0 ApiSockets=0`.

## Siguiente Paso
Continuar con **Fase VH-2** (`.ai/specs/vh-phase2-catalog-presets-and-setup-ui.md`) o hacer commit de **VH-1**.
