# Roadmap — Signal Labeling, Upstream Name Following & Technical Hover Telemetry

- **Slug**: `signal-intelligence-roadmap`
- **Estado**: `draft`
- **Fecha**: `2026-12-23`

## 1. Visión y Alcance

Este roadmap divide en **3 fases independientes** la evolución del etiquetado y diagnóstico de señal en **BroadcastMonitor**:
1. Nombrar cualquier **fuente de señal** o **salida fija** con persistencia en SQLite y trazado automático de nombres aguas arriba (*Label Following*) en salidas dependientes.
2. Asociar de forma **declarativa** métricas SNMP (`/profiles/*.json`) y de drivers nativos a puertos físicos concretos (sin OIDs literales en C#).
3. Mostrar un **popover técnico flotante** al pasar el ratón por entradas o salidas en **Signal Flow Topology** y **Router Matrix Control**, combinando ruta trazada, conector físico, `SignalEssence` y telemetría SNMP/driver (propia o heredada del origen).

---

## 2. Índice de Fases (planes independientes)

| Orden | Plan / Spec | Dependencia | Objetivo principal | Estado |
| :---: | :--- | :---: | :--- | :---: |
| **SIG-1** | [sig-phase1-port-labels-and-upstream-tracing.md](sig-phase1-port-labels-and-upstream-tracing.md) | — | *Port Aliases* persistentes en SQLite (`Fixed` \| `FollowUpstream`), resolución multi-salto en `SignalLabelResolver` (`Broadcast.Core`), API REST + SignalR `PortLabelChanged` y visualización dual/trazada en `TopologyView`, `RouterMatrixPanel` (`Mnemonic` \| `Traced` \| `#`) y `MultiviewerWallPanel`. | `done` |
| **SIG-2** | [sig-phase2-declarative-snmp-port-telemetry.md](sig-phase2-declarative-snmp-port-telemetry.md) | SIG-1 | Metadatos opcionales de puerto en `Parameter` (`PortIndex`, `PortDirection`, `Category`), mapeo declarativo SNMP (`portIndex`, `portDirection`, `portIndexOffset`, `category`) en `/profiles/*.json`, `PortTechnicalSnapshotBuilder` (local + herencia aguas arriba) y `GET /api/topology/{topologyId}/port-telemetry`. | `draft` |
| **SIG-3** | [sig-phase3-port-technical-hover-popover.md](sig-phase3-port-technical-hover-popover.md) | SIG-2 | Hook `usePortTelemetryHover` (debounce `250 ms`, gracia `150 ms`, caché TTL `2 s` invalidada por SignalR, abort en salida) y componente reutilizable `PortSignalTooltip` en `TopologyView` y `RouterMatrixPanel`. | `draft` |

---

## 3. Cómo invocar cada fase por separado

Puedes iniciar una sesión nueva (o continuar en esta) y pegar cualquiera de estos prompts:

- **Fase SIG-1**:
  > `Implementa el plan .ai/specs/sig-phase1-port-labels-and-upstream-tracing.md siguiendo SDD + TDD y las reglas de AGENTS.md.`
- **Fase SIG-2**:
  > `Implementa el plan .ai/specs/sig-phase2-declarative-snmp-port-telemetry.md siguiendo SDD + TDD y las reglas de AGENTS.md.`
- **Fase SIG-3**:
  > `Implementa el plan .ai/specs/sig-phase3-port-technical-hover-popover.md siguiendo SDD + TDD y las reglas de AGENTS.md.`

---

## 4. Invariantes Obligatorias (`AGENTS.md`)

- **7 capas estrictas de Clean Architecture**: `Core` (sin dependencias), `Contracts` (solo `Core`), `Transports` (solo bytes/red), `Protocols` (codecs/mappers puros sin sockets), `Drivers` (ISP), `Infrastructure`, `Api` (sin sockets ni `ITransport` directos).
- **ISP estricto**: prohibida una interfaz `IDevice` monolítica; la sincronización opcional de etiquetas hacia hardware usa únicamente `IRouterConfigurationControl`.
- **Cero OIDs SNMP literales en `.cs`**: todo mapeo OID → puerto/métrica vive exclusivamente en `/profiles/*.json` (sin inventar OIDs propietarios de fabricantes).
- **Cierre obligatorio de cada fase**: `dotnet build -c Release BroadcastMonitor.sln`, `dotnet test -c Release BroadcastMonitor.sln --no-build` (0 errores, 0 advertencias, 0 omitidas), `npm test --prefix web` y `npm run build --prefix web` (exit 0, 0 chunks > 500 kB), más actualización de `.ai/CURRENT_STATE.md`, `.ai/MEMORY.md` y `.ai/sessions/`.
