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

---

## 5. Metodología Obligatoria: SDD + TDD sobre Clean Architecture

### 5.1 Spec-Driven Development (SDD)

- Antes de escribir código para cualquier feature, protocolo, endpoint o refactor no trivial (exento solo en correcciones triviales de 1–3 líneas), el agente debe crear o actualizar una especificación concisa en `.ai/specs/<slug>.md` partiendo de `.ai/specs/_TEMPLATE.md` (y actualizar `SPEC_CORE.md` si cambia el alcance global).
- Toda especificación debe definir:
  1. Objetivo y no-objetivos (qué queda fuera).
  2. Impacto exacto en las 7 capas .NET y/o `web/`, confirmando que no se invierte ninguna dependencia ni se viola ISP.
  3. Contratos, DTOs o perfiles JSON declarativos (sin OIDs SNMP literales en C#).
  4. Criterios de aceptación verificables y lista de casos de prueba TDD.
- Si falta la especificación oficial de un protocolo propietario o existe ambigüedad de diseño relevante, detenerse y consultar al usuario antes de implementar.

### 5.2 Test-Driven Development (TDD — Red → Green → Refactor)

- **Red**: escribir primero el test en `tests/Broadcast.Tests` y ejecutar `dotnet test --filter <Test>` para confirmar el fallo esperado:
  - `Broadcast.Core`: invariantes, inmutabilidad y transiciones de estado.
  - `Broadcast.Protocols`: tests puros en memoria con `byte[]`/texto (cero sockets/E/S).
  - `Broadcast.Drivers`: dobles/fakes de `ITransport` / `ISnmpTransport` y aserciones explícitas de segregación de capacidades (ISP).
  - `Broadcast.Infrastructure`: concurrencia/backpressure en `InMemoryEventBus`, temporización en `PollingScheduler` y persistencia en SQLite en memoria.
  - `Broadcast.Api`: pruebas de integración con `WebApplicationFactory<Program>` y cliente SignalR (`HubConnection`).
- **Green**: implementar el código mínimo necesario respetando los límites de las 7 capas hasta pasar las pruebas.
- **Refactor**: eliminar duplicación y advertencias (`0 warnings`) manteniendo todos los tests en verde.

---

## 6. Sistema de Memoria y Continuidad de Sesiones (`.ai/`)

El repositorio mantiene una memoria persistente y compacta en `.ai/` (versionada en Git):

| Archivo | Límite | Propósito |
| :--- | :--- | :--- |
| **`.ai/CURRENT_STATE.md`** | Máx. **80 líneas** | Foto viva del estado actual (completado, en curso, próximos pasos y últimos resultados de build/test). **Se sobrescribe**, nunca se acumula. |
| **`.ai/MEMORY.md`** | Máx. **150 líneas** | Memoria estable: mapa de archivos/símbolos clave por capa, ADRs breves y trampas conocidas (*pitfalls*). |
| **`.ai/specs/<slug>.md`** | Conciso | Especificaciones SDD activas o cerradas (usar `.ai/specs/_TEMPLATE.md`). |
| **`.ai/sessions/YYYY-MM-DD-<slug>.md`** | Máx. **60 líneas** | Resumen estructurado de cada sesión: Objetivo, Cambios clave, Decisiones, Verificación y Siguiente paso. |

- **Regla obligatoria de cierre de sesión**: antes de finalizar cualquier sesión con cambios de código o arquitectura, el agente debe:
  1. Sobrescribir `.ai/CURRENT_STATE.md` con el estado verificado actual.
  2. Añadir en `.ai/MEMORY.md` únicamente hechos, ADRs o *pitfalls* duraderos.
  3. Crear `.ai/sessions/YYYY-MM-DD-<slug>.md` (respetando el límite de 60 líneas).

---

## 7. Protocolo de Eficiencia de Tokens y Contexto

- **Arranque por capas (Progressive Disclosure)**:
  1. Al iniciar una tarea nueva, leer primero **solo** `AGENTS.md`, `.ai/CURRENT_STATE.md` y `.ai/MEMORY.md` en lugar de explorar todo el repositorio.
  2. Consultar `.ai/sessions/` únicamente si se necesita contexto histórico adicional (empezando por el archivo más reciente).
  3. Usar el mapa de `.ai/MEMORY.md` para abrir directamente los archivos exactos de la capa afectada.
- **Higiene de memoria**:
  - Prohibido pegar bloques largos de código, diffs o salidas completas de terminal en `.ai/`; registrar solo rutas relativas, nombres de símbolos y resultados concisos.
  - Si `.ai/MEMORY.md` supera 150 líneas, compactar eliminando notas obsoletas o redundantes con el código.
  - Nunca leer `_ref/` salvo que la tarea trate explícitamente de portar o auditar un protocolo de referencia.
