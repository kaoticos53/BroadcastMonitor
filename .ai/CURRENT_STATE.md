# CURRENT_STATE.md — Estado Actual de BroadcastMonitor

> Mantener ≤ 80 líneas. Sobrescribir al final de cada sesión con cambios.

- **Última actualización**: 2026-12-22
- **Rama / HEAD base**: `master` (`5486c17` — **A1–A3** y **B1 HyperDeck** commiteadas; **Fase B2 SNMPv2c Traps + Ember+** completa y verificada, pendiente de commit)
- **Estado general**: **Track A (A1–A3)**, **B1 (HyperDeck)**, **B2 (SNMPv2c Traps + Ember+ S101/Glow)**, **VH-1..VH-3**, **Studio Lab (1–4)** y **Signal Flow Topology** están **completos y verificados**.

## Última Verificación Conocida
- `dotnet build -c Release BroadcastMonitor.sln`: **0 advertencias, 0 errores** (9 proyectos). *Nota: `bin/Debug` bloqueado por instancia externa de `Broadcast.Api`.*
- `dotnet test -c Release BroadcastMonitor.sln --no-build`: **222/222 superadas** (0 fallidas, 0 omitidas).
- Auditoría `AGENTS.md`: **0** OIDs SNMP literales (`1.3.6.1`) en `src/**/*.cs`, **0** sockets/`ITransport` en `src/Broadcast.Api/**/*.cs`.

## Capacidades Implementadas Recientemente
- **B2.1 (SNMPv2c Traps declarativos, `UDP 162` configurable)**:
  - `Broadcast.Contracts/ISnmpTrapReceiver.cs`: `RawSnmpTrapMessage`, `ISnmpTrapReceiver`, `ISnmpTrapHandler`.
  - `Broadcast.Transports/SnmpTrapTransport.cs`: escucha UDP (`Port=0` en tests, `AllowedCommunities`, `MessageFactory.ParseMessages`).
  - `Broadcast.Protocols/Snmp/`: `SnmpTrapDefinition`/`SnmpTrapVarbindMapping` en `SnmpProfileModels.cs`, validación en `SnmpProfileParser.cs` y `SnmpTrapMapper.cs` puro (sufijos indexados, `clearTrapOid`, varbind parameters).
  - `Broadcast.Drivers/Snmp/`: `SnmpGenericDriver` y `SnmpDeviceDriver` implementan `ISnmpTrapHandler` (polling no limpia alarmas `:trap:`).
  - `Broadcast.Infrastructure/Snmp/`: `SnmpTrapOptions`, `SnmpTrapDispatcherService` (correlación IP/loopback → dispositivo), `AddSnmpTrapReception` (deshabilitado por defecto en `appsettings` para no abrir UDP 162 en dev/tests).
  - `profiles/{ups-rfc1628,switch-ifmib}.json`: bloques `traps[]` RFC 1628 (`upsTrapOnBattery`, `upsTrapTestCompleted`) y RFC 2863 (`linkDown`/`linkUp`).
- **B2.2 (Base Ember+ `S101` + `Glow`)**:
  - `Broadcast.Protocols/EmberPlus/`: `S101Models`, `S101Codec` (BOF/EOF/CE, CRC-16 poly `0x8408` residuo `0xF0B8`, KeepAlive), `GlowModels`, `GlowCodec` (`GetDirectory`, `QualifiedNode`/`QualifiedParameter`, longitud indefinida BER).
  - `Broadcast.Drivers/EmberPlus/EmberPlusDriver.cs`: `IDeviceDriver` + `ITelemetryProvider`, respuesta automática `KeepAliveResponse`, reconexión/`CONNECTION_LOST`.
  - `Broadcast.Infrastructure/Runtime/DriverFactory.cs`: registro `"EmberPlus"` (puerto default `9000`).
- **Stack previo**: B1 (HyperDeck TCP `9993`), A1–A3, VH-1..VH-3, SW-P-08, TSL UMD v3.1/v5.0, AMWA NMOS IS-04/05, `Virtual Studio`, `Signal Probe`, `Studio Lab`, 22 fichas de catálogo y 5 perfiles SNMP.

## Próximos Pasos Candidatos
1. Hacer commit atómico de **Fase B2** (`proto-phase2-snmp-traps-and-ember`).
2. Continuar con **B3 (Alerting & Correlación)**, **Track C (C1 MCR Wall, C2 Menú contextual Signal Flow)** o **Track D (D1 Vitest, D2 Code-Splitting)**.
