# Sesión 2026-12-22 — Commit B1 + Fase B2 (SNMPv2c Traps + Ember+ S101/Glow)

## Objetivo
1. Commitear atómicamente la **Fase B1** (`proto-phase1-hyperdeck-recorder`) en `master`.
2. Implementar la **Fase B2** (`proto-phase2-snmp-traps-and-ember`): recepción declarativa de traps SNMPv2c (`UDP 162` configurable) y base Ember+ (`S101` + `Glow` BER + `EmberPlusDriver`).

## Cambios Clave
- **Commits de Fase B1**:
  - `1d96647` `feat(hyperdeck): implement HyperDeck TCP 9993 protocol, driver, simulator, API, and UI (B1)`
  - `5486c17` `docs(specs): record B1 completion and session memory`
- **B2.1 — SNMPv2c Traps**:
  - `src/Broadcast.Contracts/ISnmpTrapReceiver.cs` (`RawSnmpTrapMessage`, `ISnmpTrapReceiver`, `ISnmpTrapHandler`).
  - `src/Broadcast.Transports/SnmpTrapTransport.cs` (UDP configurable, `AllowedCommunities`, `MessageFactory.ParseMessages`).
  - `src/Broadcast.Protocols/Snmp/{SnmpProfileModels.cs,SnmpProfileParser.cs,SnmpTrapMapper.cs}` (100% puro, sufijos indexados, `clearTrapOid`).
  - `src/Broadcast.Drivers/Snmp/{SnmpGenericDriver.cs,SnmpDeviceDriver.cs}` (`ISnmpTrapHandler`, guarda `:trap:` en polling).
  - `src/Broadcast.Infrastructure/Snmp/{SnmpTrapOptions.cs,SnmpTrapDispatcherService.cs,SnmpTrapServiceCollectionExtensions.cs}`.
  - `src/Broadcast.Api/Program.cs` (`builder.Services.AddSnmpTrapReception(builder.Configuration)`).
  - `profiles/{ups-rfc1628.json,switch-ifmib.json}` (traps RFC 1628 y RFC 2863 declarativos; `"severity": "ok"` en `upsTrapTestCompleted`).
- **B2.2 — Base Ember+ (`Lawo/ember-plus`)**:
  - `src/Broadcast.Protocols/EmberPlus/{S101Models.cs,S101Codec.cs,GlowModels.cs,GlowCodec.cs}`.
  - `src/Broadcast.Drivers/EmberPlus/EmberPlusDriver.cs` (`IDeviceDriver`, `ITelemetryProvider`, KeepAlive, reconexión/`CONNECTION_LOST`).
  - `src/Broadcast.Infrastructure/Runtime/DriverFactory.cs` (`"EmberPlus"`, puerto `9000`).
- **Tests**:
  - `tests/Broadcast.Tests/SnmpTrapTests.cs` (5 tests: mapper UPS/switch, sufijos indexados, dispatcher/EventBus, UDP real en puerto efímero, validación de sintaxis OID).
  - `tests/Broadcast.Tests/EmberPlusTests.cs` (5 tests: S101 byte-stuffing/CRC/fragmentación, Glow round-trip, BER longitud indefinida, driver ISP/KeepAlive, `DriverFactory`).

## Decisiones
- `SnmpTrapServiceCollectionExtensions` lee `IConfigurationSection` directamente para no añadir el paquete `Microsoft.Extensions.Configuration.Binder` a `Broadcast.Infrastructure`.
- `SnmpTraps:Enabled = false` por defecto para no abrir puerto privilegiado `162` en dev/tests.
- `AlarmSeverity` en `Broadcast.Core` solo admite `Ok`/`Warning`/`Critical`/`Unknown`; `upsTrapTestCompleted` usa `"ok"`.

## Verificación
- `dotnet build -c Release BroadcastMonitor.sln`: **0 advertencias, 0 errores**.
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: **222/222 superadas** (0 fallidas, 0 omitidas).
- Auditoría `AGENTS.md`: `OIDs=0 ApiSockets=0`.

## Siguiente Paso
- Hacer commit de **Fase B2** o continuar con **B3**, **C1**, **C2**, **D1** o **D2**.
