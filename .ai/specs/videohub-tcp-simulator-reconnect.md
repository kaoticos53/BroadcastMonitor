# Spec: Simulador TCP de Videohub y Reconexión Automática

- **Slug**: `videohub-tcp-simulator-reconnect`
- **Estado**: `done`
- **Fecha**: `2026-12-20`

## 1. Objetivo y No-Objetivos
- **Objetivo**: crear un simulador TCP local en `tools/Broadcast.Simulators` (puerto `9990` por defecto o libre `0` en tests) que emule Blackmagic Videohub y validar el ciclo real de conexión, conmutación (`TakeAsync`), caída de socket (`AlarmRaisedEvent`), reconexión automática (`AlarmClearedEvent`) y difusión multi-cliente.
- **No-objetivos**: emular hardware propietario no documentado en `_ref/bmd-videohub` ni añadir interfaz gráfica al simulador.

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Core` | Sin cambios | N/A |
| `Broadcast.Contracts` | `IRouterControl.TakeAsync(...)` (delegando en `RouteAsync`) | Sí |
| `Broadcast.Transports` | Sin cambios (`TcpTransport` ya soporta backoff y timeouts) | N/A |
| `Broadcast.Protocols` | Sin cambios (`VideohubCodec` puro reutilizado por el simulador) | N/A |
| `Broadcast.Drivers` | `VideohubDriver`: `TakeAsync`, tolerancia a `TimeoutException` en lectura ociosa, emisión de `AlarmRaisedEvent`/`AlarmClearedEvent` (`CONNECTION_LOST`) y bucle de reconexión automática | Sí (mantiene ISP: `IDeviceDriver`, `IRouterControl`) |
| `tools/Broadcast.Simulators` | App de consola independiente (`VideohubTcpSimulator`, `Program.cs`) | Solo `Broadcast.Protocols` |
| `tests/Broadcast.Tests` | `VideohubTcpSimulatorIntegrationTests` | Sí |

## 3. Contratos y Comportamiento
- Simulador TCP (`\n\n` delimiters): envía volcado inicial (`PROTOCOL PREAMBLE`, `VIDEOHUB DEVICE`, `INPUT LABELS`, `OUTPUT LABELS`, `VIDEO OUTPUT ROUTING`, `VIDEO OUTPUT LOCKS`, `END PRELUDE`). Al recibir `VIDEO OUTPUT ROUTING:` responde `ACK\n\n` y difunde el bloque actualizado a todos los clientes conectados.
- Consola interactiva: `[D]` cortar conexión y dejar de escuchar, `[R]` volver a escuchar en el mismo puerto, `[S]` estado, `[Q]` salir.
- Alarma de enlace caído: código `CONNECTION_LOST`, severidad `Critical`, estado `Active` al caer el socket y `Cleared` al reconectar.

## 4. Plan TDD (Red → Green → Refactor)
- [ ] **Red**: `VideohubTcpSimulatorIntegrationTests` (falla por `TakeAsync` ausente y falta de alarma/reconexión en `VideohubDriver`).
- [ ] **Green**: añadir `TakeAsync` en `IRouterControl` y `VideohubDriver` + reconexión y alarma `CONNECTION_LOST`.
- [ ] **Refactor**: `0 warnings`, `dotnet build`, `dotnet test`.

## 5. Criterios de Aceptación
- [ ] Simulador funciona en puerto `9990` y en puerto efímero `0` re-enlazando al mismo puerto tras `[D]` → `[R]`.
- [ ] `TakeAsync` actualiza estado interno del simulador y emite `CrosspointChangedEvent`.
- [ ] Corte de socket emite `AlarmRaisedEvent` (`CONNECTION_LOST`); restauración reconecta automáticamente y emite `AlarmClearedEvent`.
- [ ] `dotnet build` y `dotnet test` terminan con código 0.
