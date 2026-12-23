# Spec: TWIN-3 — Simuladores reales SNMPv2c Agent + Traps y Ember+ (`S101`/`Glow`)

- **Slug**: `twin-phase3-snmp-and-emberplus-protocol-simulators`
- **Estado**: `draft`
- **Fecha**: `2026-12-23`
- **Roadmap**: [digital-twin-simulators-roadmap.md](digital-twin-simulators-roadmap.md) (Fase 3 de 5)
- **Dependencia**: `TWIN-1`

## 1. Objetivo y No-Objetivos
- **Objetivo**: Completar la paridad 100 % de protocolos reales en `tools/Broadcast.Simulators` incorporando los dos protocolos que aún carecen de simulador propio:
  1. **`SnmpAgentSimulator`**: agente SNMPv2c UDP (puerto configurable, default `16100` en loopback o `161` en IP dedicada) dirigido **exclusivamente por los perfiles declarativos `/profiles/*.json`** (`SnmpProfileParser`), capaz de responder `GET`, `GETNEXT` y `GETBULK`, permitir editar métricas en vivo y disparar **SNMPv2c Traps reales** hacia el receptor configurado (`SnmpTrapTransport` o un equipo externo).
  2. **`EmberPlusTcpSimulator`**: servidor TCP (default `9000`) que reutiliza `S101Codec` y `GlowCodec` (`Broadcast.Protocols`), soporta framing `S101` + KeepAlive, responde `GetDirectory` exponiendo un árbol configurable de parámetros, permite modificar valores en vivo y empuja notificaciones reales al cliente conectado (`EmberPlusDriver`).
  3. Integrar ambos en `SimulatorHostManager`, `SimulatorControlHttpServer` (Wire Log, `/state`, `/action`, `/faults`) y en el mapeo de aprovisionamiento de `TWIN-2` (si ya está implementado).
- **No-objetivos**:
  - **Prohibido** escribir OIDs SNMP literales (`1.3.6.1...`) en código C#: todo OID proviene del archivo `/profiles/*.json` cargado.
  - No inventar protocolos propietarios ni modificar la especificación de `S101Codec`/`GlowCodec` más allá de helpers de codificación puros si faltase alguno.
  - No añadir aún la UI visual (`TWIN-4`).

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | Ninguno. | N/A |
| `Broadcast.Contracts` | Ninguno. | N/A |
| `Broadcast.Transports` | Ninguno. | N/A |
| `Broadcast.Protocols` | Solo si `S101Codec` / `GlowCodec` necesita helpers puros de serialización de respuesta servidor (sin E/S ni sockets). | Sí |
| `Broadcast.Drivers` | Ninguno. | N/A |
| `Broadcast.Infrastructure` | Añadir mapeo de `Snmp` (`profilePath` → perfil en `profiles/`) y `EmberPlus` al aprovisionamiento del daemon (si `TWIN-2` ya está presente). | Sí |
| `Broadcast.Api` | Ninguno. | N/A |
| `tools/Broadcast.Simulators` | Referencia a `Lextm.SharpSnmpLib` en `Broadcast.Simulators.csproj`; nuevos `SnmpAgentSimulator.cs` y `EmberPlusTcpSimulator.cs`; registro en `SimulatorHostManager.cs`, `SimulatorProfileLoader` y `Program.cs`. | Sí (aislado en `tools/`). |
| `profiles/` | Ninguno (reutiliza `generic-mib2.json`, `ups-rfc1628.json`, `switch-ifmib.json`, `lab-sdi-sfp-probe.json`, etc.). | Sí |
| `web/` | Ninguno. | N/A |
| `tests/Broadcast.Tests` | Tests de interoperabilidad real: `SnmpGenericDriver` ↔ `SnmpAgentSimulator`, `SnmpTrapTransport` ↔ traps reales y `EmberPlusDriver` ↔ `EmberPlusTcpSimulator`. | Sí |

## 3. Contratos, DTOs o Esquema Declarativo

### 3.1 `SnmpAgentSimulator` (`tools/Broadcast.Simulators/SnmpAgentSimulator.cs`)
- Entrada: `profilePath` (validado contra path traversal dentro de `profiles/`), `community` (default `"public"`), `bindAddress`, `port`, `trapTargetHost`, `trapTargetPort`, `FaultInjector`.
- Carga métricas y traps mediante `SnmpProfileParser` (`Broadcast.Protocols.Snmp`). **Cero OIDs literales en C#**.
- Soporta:
  - `GET`, `GETNEXT` y `GETBULK` sobre los OIDs del perfil (incluyendo tablas `walk` con filas indexadas).
  - Respeto de `FaultInjector` (`ExtraLatencyMs`, `TimeoutNoAck`, `PacketLossPercent`).
  - `GET /control/instances/{id}/state`: devuelve lista de métricas/OIDs actuales, valores, comunidad, `trapTarget`, última petición y contadores.
  - `POST /control/instances/{id}/action`:
    - `set_metric`: `{ "metricId": "...", "value": ..., "index": 0 }` — cambia el valor servido por SNMP al instante.
    - `send_trap`: `{ "trapId": "..." }` — construye y envía un paquete **SNMPv2c Trap real** por UDP a `trapTargetHost:trapTargetPort` usando la definición de `traps[]` del perfil JSON.
  - Registro completo en `ProtocolWireLog` (`RX` GET/GETNEXT/GETBULK, `TX` RESPONSE/TRAP, `FAULT` drop/timeout).

### 3.2 `EmberPlusTcpSimulator` (`tools/Broadcast.Simulators/EmberPlusTcpSimulator.cs`)
- Entrada: árbol inicial declarativo de parámetros (`id`, `label`, `type`, `value`, `min`, `max`, `unit`), `bindAddress`, `port` (default `9000`), `FaultInjector`.
- Reutiliza `S101Codec` y `GlowCodec` (`Broadcast.Protocols.EmberPlus`):
  - Responde `S101` KeepAlive requests.
  - Responde `GetDirectory` devolviendo el árbol `Glow` completo.
  - Empuja actualizaciones `Parameter` a todos los clientes TCP conectados al ejecutarse una acción `set_parameter`.
  - Respeta `DropConnection`, `ExtraLatencyMs` y `TimeoutNoAck`.
- `GET /control/instances/{id}/state`: clientes conectados y tabla plana/jerárquica de parámetros.
- `POST /control/instances/{id}/action`: `set_parameter` (`path`, `value`).
- Registro completo en `ProtocolWireLog`.

## 4. Plan TDD (Red → Green → Refactor)
- [ ] **Red**:
  - `SnmpAgentSimulator_ServesProfileMetrics_ToRealSnmpGenericDriver`: carga `ups-rfc1628.json` o `lab-sdi-sfp-probe.json`, cambia un valor con `set_metric` y verifica que `SnmpGenericDriver` real lee el nuevo valor por UDP.
  - `SnmpAgentSimulator_SendsRealV2cTrap_ReceivedBySnmpTrapTransport`: dispara `send_trap` y comprueba que `SnmpTrapTransport` + `SnmpTrapMapper` decodifican el trap real y levantan la alarma `:trap:` correspondiente.
  - `SnmpAgentSimulator_RespectsFaultInjector_TimeoutAndPacketLoss`: verifica timeout limpio y registro en `ProtocolWireLog`.
  - `EmberPlusTcpSimulator_ServesGlowDirectory_AndPushesUpdates_ToRealEmberPlusDriver`: el driver real `EmberPlusDriver` conecta por TCP, recibe el directorio, recibe un cambio en vivo tras `set_parameter` y verifica tramas `S101` en `ProtocolWireLog`.
  - Verificación estática: **0** coincidencias de `1.3.6.1` en `src/**/*.cs` y `tools/**/*.cs`.
- [ ] **Green**: Implementar `SnmpAgentSimulator`, `EmberPlusTcpSimulator` e integrarlos en `SimulatorHostManager` / `SimulatorControlHttpServer` / `Program.cs`.
- [ ] **Refactor**: Revisar fugas de sockets al hacer `DisposeAsync`, comprobar `0 warnings` y ejecutar `dotnet build -c Release BroadcastMonitor.sln` y `dotnet test -c Release BroadcastMonitor.sln --no-build`.

## 5. Criterios de Aceptación
- [ ] Un equipo SNMP real en modo `Simulated` (`SnmpGenericDriver`) lee métricas reales y recibe traps reales desde `SnmpAgentSimulator` usando únicamente `/profiles/*.json`.
- [ ] Un equipo Ember+ real en modo `Simulated` (`EmberPlusDriver`) conecta por TCP `9000` y recibe actualizaciones en tiempo real desde `EmberPlusTcpSimulator`.
- [ ] `0` OIDs SNMP literales (`1.3.6.1`) en todo el código C# (`src/` y `tools/`).
- [ ] Ambos simuladores aparecen en `GET /control/instances/{id}/state` y registran tramas en `ProtocolWireLog`.
