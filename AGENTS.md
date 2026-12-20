# AGENTS.md — Reglas de Arquitectura y Desarrollo de BroadcastMonitor

Este documento define las reglas obligatorias que todo agente y desarrollador debe cumplir en el repositorio **BroadcastMonitor**, una plataforma modular de control y monitorización de equipos broadcast (matrices de vídeo, multiviewers, servidores y hardware genérico vía SNMP/TCP/Serie).

---

## 1. Stack Tecnológico Obligatorio

- **Backend**: .NET 10 / C#
  - API HTTP: ASP.NET Core Minimal APIs.
  - Tiempo real: SignalR (`MonitoringHub`).
  - Mensajería interna: `System.Threading.Channels`.
  - Persistencia ligera: Entity Framework Core + SQLite.
- **Frontend**: React + TypeScript + Vite
  - Cliente de tiempo real: `@microsoft/signalr`.
- **Tests**: xUnit ubicado en `tests/Broadcast.Tests`.

---

## 2. Clean Architecture y SOLID Estrictos (7 Proyectos)

La solución backend se estructura estrictamente en **7 proyectos** bajo `src/` (más `tests/Broadcast.Tests`). Ningún proyecto puede saltarse su responsabilidad ni invertir el sentido de las dependencias.

| Proyecto | Responsabilidad exclusiva | Dependencias permitidas |
| :--- | :--- | :--- |
| **`Broadcast.Core`** | Exclusivamente `record`s y `enum`s canónicos del dominio: `Device`, `Parameter`, `Alarm`, `Command`, `Crosspoint`, `ConnectionState` (y enums auxiliares puros del dominio). | **Ninguna** (cero dependencias de red, E/S, bases de datos o paquetes NuGet externos; solo BCL de .NET). |
| **`Broadcast.Contracts`** | Interfaces segregadas por capacidad: `ITransport`, `IProtocolCodec<TMessage>`, `IDeviceDriver`, `ITelemetryProvider`, `IAlarmSource`, `IRouterControl`, `IEventBus`. | Solo `Broadcast.Core`. |
| **`Broadcast.Transports`** | Solo mueve bytes (`TcpTransport`, `UdpTransport`, `SerialTransport`, `SnmpTransport`). Debe implementar timeouts explícitos, propagación estricta de `CancellationToken` y reconexión con backoff exponencial. | `Broadcast.Core`, `Broadcast.Contracts` y librerías estrictas de transporte (p. ej. puerto serie / cliente SNMP de bajo nivel). |
| **`Broadcast.Protocols`** | Codecs puros y sin estado de red (`IProtocolCodec<TMessage>`). 100 % testeables con arrays de bytes (`ReadOnlyMemory<byte>` / `byte[]`) o texto sin abrir sockets ni acceder a E/S. | Solo `Broadcast.Core` y `Broadcast.Contracts` (sin sockets ni red). |
| **`Broadcast.Drivers`** | Ensambla un `ITransport` + un `IProtocolCodec<TMessage>` (o perfil SNMP) y mapea al dominio canónico. Implementa `IDeviceDriver` más únicamente las interfaces de capacidad reales del equipo (`ITelemetryProvider`, `IAlarmSource`, `IRouterControl`, etc.). | `Broadcast.Core`, `Broadcast.Contracts`, `Broadcast.Protocols` (y resolución vía contratos de transporte). |
| **`Broadcast.Infrastructure`** | `InMemoryEventBus` basado en `System.Threading.Channels`, `PollingScheduler` y persistencia ligera en SQLite con EF Core. | `Broadcast.Core`, `Broadcast.Contracts`, `Broadcast.Transports`, `Broadcast.Drivers` y paquetes EF Core / SQLite. |
| **`Broadcast.Api`** | Composición (DI), Minimal APIs y `MonitoringHub` (SignalR). **Nunca** abre sockets ni habla con `ITransport` directamente; solo consume `IEventBus` y los servicios/contratos de aplicación. | `Broadcast.Core`, `Broadcast.Contracts`, `Broadcast.Infrastructure` (y registro DI de `Broadcast.Transports` / `Broadcast.Protocols` / `Broadcast.Drivers`). |

---

## 3. Prohibiciones Estrictas

1. **Prohibida la interfaz `IDevice` monolítica**: las capacidades de los dispositivos deben segregarse siempre (ISP) mediante `IDeviceDriver`, `ITelemetryProvider`, `IAlarmSource`, `IRouterControl` u otras interfaces específicas por capacidad.
2. **Prohibido hardcodear OIDs SNMP en C#**: queda terminantemente prohibido escribir OIDs SNMP literales en código fuente `.cs`. Todo equipo SNMP (tablas, parámetros, alarmas, escalas y tipos) debe definirse en perfiles JSON declarativos dentro del directorio `/profiles`.
3. **Prohibido inventar protocolos propietarios**: queda terminantemente prohibido inventar comandos, tramas binarias/ASCII, códigos de estado o enumeraciones de protocolos propietarios si el usuario no ha aportado su especificación oficial o documentación. Si falta la especificación, el agente debe detenerse y solicitarla antes de escribir código.
4. **Prohibido acoplar `Broadcast.Api` a sockets o transportes**: los endpoints HTTP y `MonitoringHub` jamás interactúan directamente con TCP, UDP, Serie o SNMP; toda telemetría, alarmas y estados fluyen a través de `IEventBus`.
5. **Prohibida la E/S o estado de red en `Broadcast.Core` y `Broadcast.Protocols`**: los codecs deben poder probarse de forma determinista únicamente con buffers de bytes o cadenas en memoria.
6. **Prohibida la lógica de negocio o parseo de protocolo en `Broadcast.Transports`**: el transporte únicamente gestiona conexión, reconexión con backoff exponencial, timeouts y envío/recepción de datos crudos.

---

## 4. Calidad, Pruebas y Verificación Obligatoria

- **Tests unitarios en `tests/Broadcast.Tests` (xUnit)**:
  - `Broadcast.Protocols` debe cubrirse con tests deterministas usando arrays de bytes / texto sin abrir sockets.
  - `Broadcast.Drivers` debe probarse mediante dobles/fakes de `ITransport`.
  - `Broadcast.Infrastructure` debe incluir tests de concurrencia y entrega de eventos de `InMemoryEventBus` y de persistencia en SQLite (p. ej. SQLite en memoria).
- **Regla de cierre de fase (obligatoria)**:
  - Antes de dar por cerrada **cualquier fase** con código .NET, es obligatorio ejecutar:
    ```bash
    dotnet build
    dotnet test
    ```
  - Ambos comandos deben finalizar con **código de salida 0** y sin pruebas omitidas o fallidas.
  - En fases con cambios de frontend, además debe verificarse la compilación TypeScript/Vite (`npm run build`).
- **Buenas prácticas C#**:
  - Habilitar `Nullable` y `ImplicitUsings` de forma consistente.
  - Usar `CancellationToken` en toda operación asíncrona; prohibido `async void` y bloqueos síncronos (`.Result`, `.Wait()`).
  - Respetar inmutabilidad en los modelos de `Broadcast.Core` (`record` / `readonly record struct`).
