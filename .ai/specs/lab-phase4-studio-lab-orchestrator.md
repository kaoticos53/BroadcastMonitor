# Spec: Fase 4 — Orquestador de Laboratorio (Studio Lab) y Consola de Inyección de Fallos

- **Slug**: `lab-phase4-studio-lab-orchestrator`
- **Estado**: `done`
- **Fecha**: `2026-12-22`
- **Roadmap**: [broadcast-lab-roadmap.md](broadcast-lab-roadmap.md)

## 1. Objetivo y No-Objetivos
- **Objetivo**: Permitir cargar con **un clic** un entorno completo de productora o cadena de TV (`Productora TV Básica` o `Cadena Broadcast SDI + IP`) —registrando equipos, topología `Signal Flow` pre-cableada puerto a puerto y *Salvos* MCR— y controlar en vivo la **inyección de fallos** sobre simuladores externos (`tools/Broadcast.Simulators`) y fuentes virtuales desde la interfaz web.
- **No-objetivos**: No despliega contenedores Docker desde la API ni ejecuta comandos de shell arbitrarios desde el backend; la comunicación con `Broadcast.Simulators` se hace exclusivamente vía HTTP/REST (`IHttpRestTransport`) cuando `--control-port` está activo.

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `tools/Broadcast.Simulators` | Servidor de control local opcional (`--control-port 8099`, bind por defecto `127.0.0.1`) sobre `TcpListener` reutilizando el patrón de `NmosHttpSimulator`: lista simuladores activos y activa/desactiva reglas en `FaultInjector` en tiempo real sin reiniciar el proceso. | Sí (solo `Broadcast.Protocols`) |
| `simulators/` | 2 escenarios completos (`productora-tv-basica.json`, `cadena-broadcast-sdi-ip.json`) y sus plantillas de topología en `simulators/topologies/` y salvos iniciales. | N/A |
| `Broadcast.Core` | Records `StudioLabScenario`, `LabDeviceSpec`, `LabApplyResult`, `LabFaultRequest`, `LabFaultResult`. | Sí (cero dependencias externas) |
| `Broadcast.Contracts` | Interfaz segregada `IStudioLabService` (`ListScenariosAsync`, `ApplyScenarioAsync`, `InjectFaultAsync`). | Sí (solo `Broadcast.Core`) |
| `Broadcast.Transports` | Ninguno (reutiliza `IHttpRestTransport`). | N/A |
| `Broadcast.Protocols` | Ninguno. | N/A |
| `Broadcast.Drivers` | Ninguno. | N/A |
| `Broadcast.Infrastructure` | `StudioLabOptions` (`Enabled`, `ScenariosDirectory`, `SimulatorControlBaseUrl`), `StudioLabService` (lee escenarios JSON, registra configs vía `IDeviceManager`, siembra topología/salvos en repositorios y reenvía fallos vía `IHttpRestTransport`). | Sí |
| `Broadcast.Api` | Endpoints `/api/lab/scenarios` (`Viewer`), `/api/lab/scenarios/{id}/apply` (`Admin`), `/api/lab/faults` (`Operator`); deshabilitados por defecto en producción (`StudioLab:Enabled=false`). Auditoría `LAB_APPLY` / `LAB_FAULT`. | Sí (cero sockets / `ITransport`) |
| `web/` | Componente `StudioLabDrawer.tsx` accesible desde la barra superior: selector de escenarios con botón `Apply Scenario`, guía de comando CLI/Docker para `Broadcast.Simulators` y switches de fallos en vivo (cámara `LOS`, caída TCP Videohub, latencia NMOS, corte `UPS`). | Sí |

## 3. Contratos, DTOs o Esquema Declarativo
- **Escenario declarativo (`simulators/<id>.json` / extensión retrocompatible)**:
  - `id`, `name`, `description`, `devices[]` (configuraciones `DeviceConfiguration` + `blueprintId` opcional), `topologyPath` (JSON relativo dentro de `simulators/topologies/`), `salvos[]` (`RoutingSalvo`).
- **Control HTTP de `Broadcast.Simulators` (`--control-port 8099`, bind `127.0.0.1`)**:
  - `GET /control/status` → lista de instancias activas y estado de `FaultInjector`.
  - `POST /control/faults` → `{ deviceId, faultType: "drop_connection" | "latency" | "corrupt_frame" | "clear", durationSeconds?, latencyMs? }`.
- **Endpoints `Broadcast.Api`**:
  - `GET /api/lab/scenarios` (`Viewer`) → `IReadOnlyList<StudioLabScenario>`
  - `POST /api/lab/scenarios/{scenarioId}/apply` (`Admin`) → `LabApplyResult` (idempotente: actualiza si ya existe)
  - `POST /api/lab/faults` (`Operator`) → `LabFaultResult` (`503` con mensaje claro si el simulador externo no tiene `--control-port` levantado)
- **Seguridad**: `StudioLab:Enabled` por defecto `true` solo en `Development` y `false` en `Production`; en producción `/api/lab/*` devuelve `404` o `403` para no exponer controles de laboratorio.
- **Confirmación de reglas**: sin `IDevice` monolítica, sin OIDs SNMP literales en `.cs`, sin sockets ni `ITransport` en `Broadcast.Api` (reutiliza `IHttpRestTransport`).

## 4. Plan TDD (Red → Green → Refactor)
- [x] **Red**: crear `tests/Broadcast.Tests/StudioLabOrchestratorTests.cs`:
  - Carga y validación de `productora-tv-basica.json` y `cadena-broadcast-sdi-ip.json` (sin path traversal).
  - Aplicación idempotente del escenario: crea configuraciones, siembra topología pre-cableada y salvos en SQLite en memoria.
  - `InjectFaultAsync` delega en `IHttpRestTransport` fake y maneja graceful error cuando el simulador no responde.
  - `StudioLab:Enabled=false` bloquea `/api/lab/*` en entorno `Production`.
  - RBAC: `Viewer` lista, `Operator` inyecta fallos, solo `Admin` aplica escenarios.
  - Test de integración del endpoint `--control-port` de `Broadcast.Simulators` sobre puerto efímero `0`.
- [x] **Green**: implementar `tools/Broadcast.Simulators` → `simulators/` → `Core` → `Contracts` → `Infrastructure` → `Api` → `web/`.
- [x] **Refactor**: 0 warnings; ejecutar `dotnet build`, `dotnet test` y `npm run build --prefix web`.

## 5. Criterios de Aceptación
- [x] Un usuario en `Development` abre `Studio Lab`, elige `Productora TV Básica` o `Cadena Broadcast SDI + IP` y con un clic ve los equipos, la topología completa puerto a puerto y los salvos listos para operar.
- [x] Los switches de fallo en vivo permiten cortar una cámara, añadir latencia NMOS o tumbar el enlace TCP de Videohub y comprobar al instante alarmas, propagación `Upstream Fault` y *Signal Probe*.
- [x] En `Production` con `StudioLab:Enabled=false`, los endpoints de laboratorio quedan desactivados.
- [x] `dotnet build`, `dotnet test` y `npm run build --prefix web` terminan con código 0.
