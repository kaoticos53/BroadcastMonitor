# Spec: Fase B2 — SNMPv2c Traps (`UDP 162`) y Base Ember+ (`S101` / `Glow`)

- **Slug**: `proto-phase2-snmp-traps-and-ember`
- **Estado**: `draft`
- **Fecha**: `2026-12-22`
- **Roadmap**: [evolution-roadmap.md](evolution-roadmap.md)

> [!IMPORTANT]
> **Reglas `AGENTS.md` §3.2 y §3.3**:
> 1. **Prohibido hardcodear OIDs SNMP en `.cs`**: toda definición de traps (`trapOid`, `clearTrapOid`, `varbindMappings`) vive exclusivamente en `/profiles/*.json`.
> 2. **Sub-hito Ember+ (S101/Glow)**: antes de escribir código del codec binario Ember+, confirmar/aportar la especificación oficial de Lawo Ember+ (`S101` framing + `Glow` BER/ASN.1).

## 1. Objetivo y No-Objetivos
- **Objetivo**:
  - **Sub-hito B2.1 (SNMP Traps)**: recibir traps SNMPv2c asíncronos en `UDP 162` (puerto configurable) y mapearlos declarativamente desde perfiles JSON hacia `AlarmRaisedEvent`, `AlarmClearedEvent` y `ParameterChangedEvent` en `IEventBus`.
  - **Sub-hito B2.2 (Ember+)**: diseñar/implementar el codec puro `S101Codec` + `GlowCodec` en `Broadcast.Protocols/EmberPlus` y un driver base ISP una vez validada la especificación oficial.
- **No-objetivos**: No incluye SNMPv3 USM traps en la primera iteración ni escritura completa de árboles Ember+ complejos.

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | Sin cambios requeridos (reutiliza `Alarm`, `Parameter`, `Device`). | Sí |
| `Broadcast.Contracts` | Interfaz segregada `ISnmpTrapReceiver` + `RawSnmpTrapMessage` (sin romper `ISnmpTransport`). | Sí (solo `Broadcast.Core`) |
| `Broadcast.Transports` | `SnmpTrapTransport` (`UDP 162` configurable, `0` efímero en tests, `CancellationToken`, sin lógica de negocio). | Sí |
| `Broadcast.Protocols` | Ampliación declarativa de `SnmpProfileModels.cs` (`traps[]`) + `SnmpTrapMapper.cs` puro (y `EmberPlus/` en B2.2 tras confirmar spec). | Sí (cero sockets/E/S) |
| `Broadcast.Drivers` | Extensión opcional de `SnmpDeviceDriver` o helper para aplicar un `RawSnmpTrapMessage` contra su perfil. | Sí |
| `Broadcast.Infrastructure` | `SnmpTrapDispatcherService` (`BackgroundService` correlaciona IP origen → dispositivo registrado y publica en `IEventBus`); `profiles/{ups-rfc1628,switch-ifmib}.json` ampliados con `traps[]`. | Sí |
| `Broadcast.Api` | Solo registro DI y opción `SnmpTraps:Enabled` / `SnmpTraps:Port` (deshabilitado en tests si `Port` no se fija). | Sí (cero sockets / `ITransport`) |
| `profiles/` | Bloque opcional `traps[]` en `ups-rfc1628.json` y `switch-ifmib.json`. | N/A |
| `web/` | Ninguno (las alarmas/parámetros llegan automáticamente vía SignalR existente). | N/A |

## 3. Contratos, DTOs o Esquema Declarativo
- **Esquema `traps[]` en `/profiles/*.json`**:
  ```json
  {
    "trapOid": "<OID-en-JSON>",
    "alarmCode": "LINK_DOWN",
    "severity": "Critical",
    "messageTemplate": "Interface {ifIndex} link down",
    "clearTrapOid": "<OID-clear-en-JSON>",
    "varbindMappings": [{ "oid": "<OID>", "name": "ifIndex" }]
  }
  ```
- **Confirmación de reglas**: **0** OIDs literales (`1.3.6.1`) en `src/**/*.cs`, **0** sockets en `Broadcast.Api`, sin `IDevice` monolítica.

## 4. Plan TDD (Red → Green → Refactor)
- [ ] **Red**:
  - `SnmpTrapMapperTests` (puro): coincidencia de `trapOid`, plantilla con varbinds, `clearTrapOid` limpia alarma y trap desconocido se ignora sin lanzar excepción.
  - `SnmpTrapDispatcherServiceTests` (fake `ISnmpTrapReceiver`): correlaciona IP origen → `deviceId` y publica `AlarmRaisedEvent`/`AlarmClearedEvent` en `InMemoryEventBus`.
  - Auditoría automática: `0` apariciones de `1.3.6.1` en `src/**/*.cs`.
- [ ] **Green**: implementar B2.1 (`Contracts` → `Transports` → `Protocols` → `Infrastructure` → `profiles/` → DI en `Api`). Sub-hito B2.2 solo tras confirmar spec Ember+.
- [ ] **Refactor**: 0 warnings; ejecutar `dotnet build` y `dotnet test`.

## 5. Criterios de Aceptación
- [ ] Los traps SNMPv2c levantan y limpian alarmas en tiempo real usando únicamente definiciones JSON de `/profiles`.
- [ ] La auditoría de `AGENTS.md` confirma `0` OIDs SNMP literales en código `.cs` y `0` sockets en `Broadcast.Api`.
- [ ] `dotnet build` y `dotnet test` terminan con código 0.
