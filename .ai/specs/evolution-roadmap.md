# Roadmap de Evolución — BroadcastMonitor (Tracks A–D)

- **Slug**: `evolution-roadmap`
- **Estado**: `draft`
- **Fecha**: `2026-12-22`

## 1. Visión General

Este roadmap organiza las **10 mejoras propuestas** para **BroadcastMonitor** en **4 tracks independientes** y **10 planes ejecutables por separado** bajo `.ai/specs/`, manteniendo estrictamente la arquitectura limpia de 7 capas, ISP, SDD + TDD y las prohibiciones de `AGENTS.md`.

> **Paso previo recomendado**: hacer commits atómicos de las fases **VH-1, VH-2 y VH-3** (roadmap [videohub-roadmap.md](videohub-roadmap.md)) antes de iniciar cualquiera de estos planes.

---

## 2. Índice de Fases

### Track A — Control MCR y Automatización
| Orden | Plan / Spec | Objetivo principal | Depende de | Estado |
| :---: | :--- | :--- | :--- | :---: |
| **A1** | [mcr-phase1-rules-auto-failover.md](mcr-phase1-rules-auto-failover.md) | Motor declarativo `Trigger → Action` y *Auto-Failover* N+1 con `HoldOff`/`Cooldown` en SQLite. | — | `done` |
| **A2** | [mcr-phase2-tieline-multirouter.md](mcr-phase2-tieline-multirouter.md) | Enrutamiento automático multi-router por *tie-lines* libres con rollback *best-effort*. | — | `done` |
| **A3** | [mcr-phase3-router-snapshots-diff.md](mcr-phase3-router-snapshots-diff.md) | Snapshots completos de matrices, *drift detection* (diff) y restauración selectiva. | VH-1, VH-2 | `done` |

### Track B — Protocolos Broadcast y Alerting
| Orden | Plan / Spec | Objetivo principal | Depende de | Estado |
| :---: | :--- | :--- | :--- | :---: |
| **B1** | [proto-phase1-hyperdeck-recorder.md](proto-phase1-hyperdeck-recorder.md) | Driver, codec, simulador y UI para **Blackmagic HyperDeck** (TCP `9993`, `IMediaRecorderControl`). | — *(spec oficial v1.12 verificada)* | `done` |
| **B2** | [proto-phase2-snmp-traps-and-ember.md](proto-phase2-snmp-traps-and-ember.md) | **SNMPv2c Traps (`UDP 162`)** declarativos en JSON y base **Ember+ (S101/Glow)**. | — *(specs RFC 1628/2863 y Lawo Ember+ verificadas)* | `done` |
| **B3** | [proto-phase3-alarm-notifications-correlation.md](proto-phase3-alarm-notifications-correlation.md) | Correlación de alarmas raíz, anti-flapping y despacho Webhook / Slack / Teams / Discord / Syslog RFC 5424. | — | `draft` |

### Track C — Experiencia de Usuario (Sala de Control MCR)
| Orden | Plan / Spec | Objetivo principal | Depende de | Estado |
| :---: | :--- | :--- | :--- | :---: |
| **C1** | [ux-phase1-mcr-wall-kiosk-mode.md](ux-phase1-mcr-wall-kiosk-mode.md) | Modo **MCR Wall / Kiosk** a pantalla completa con presets, ticker de alarmas y SLA uptime 24h. | — | `draft` |
| **C2** | [ux-phase2-topology-quick-context-actions.md](ux-phase2-topology-quick-context-actions.md) | Menú contextual (*click derecho*) sobre puertos/nodos en `Signal Flow` (label, lock `O`/`U`/`F`, `Take Mode`, Probe). | VH-1, VH-3 | `draft` |

### Track D — Calidad Técnica y Rendimiento
| Orden | Plan / Spec | Objetivo principal | Depende de | Estado |
| :---: | :--- | :--- | :--- | :---: |
| **D1** | [qual-phase1-frontend-vitest-suite.md](qual-phase1-frontend-vitest-suite.md) | Suite de tests frontend con **Vitest + Testing Library + jsdom** integrada en CI. | — | `draft` |
| **D2** | [qual-phase2-web-code-splitting-perf.md](qual-phase2-web-code-splitting-perf.md) | Code-splitting (`React.lazy` + `manualChunks`) para reducir el bundle `web/` (< 500 kB). | — | `draft` |

---

## 3. Cómo invocar cada fase por separado

Puedes iniciar una sesión nueva y pegar cualquiera de estos prompts:

- **A1 (Auto-Failover)**: `Implementa el plan .ai/specs/mcr-phase1-rules-auto-failover.md siguiendo SDD + TDD y las reglas de AGENTS.md.`
- **A2 (Tie-Lines)**: `Implementa el plan .ai/specs/mcr-phase2-tieline-multirouter.md siguiendo SDD + TDD y las reglas de AGENTS.md.`
- **A3 (Snapshots & Diff)**: `Implementa el plan .ai/specs/mcr-phase3-router-snapshots-diff.md siguiendo SDD + TDD y las reglas de AGENTS.md.`
- **B1 (HyperDeck)**: `Implementa el plan .ai/specs/proto-phase1-hyperdeck-recorder.md siguiendo SDD + TDD y las reglas de AGENTS.md.`
- **B2 (SNMP Traps & Ember+)**: `Implementa el plan .ai/specs/proto-phase2-snmp-traps-and-ember.md siguiendo SDD + TDD y las reglas de AGENTS.md.`
- **B3 (Notificaciones & Correlación)**: `Implementa el plan .ai/specs/proto-phase3-alarm-notifications-correlation.md siguiendo SDD + TDD y las reglas de AGENTS.md.`
- **C1 (MCR Wall / Kiosk)**: `Implementa el plan .ai/specs/ux-phase1-mcr-wall-kiosk-mode.md siguiendo SDD + TDD y las reglas de AGENTS.md.`
- **C2 (Menú contextual Signal Flow)**: `Implementa el plan .ai/specs/ux-phase2-topology-quick-context-actions.md siguiendo SDD + TDD y las reglas de AGENTS.md.`
- **D1 (Vitest Frontend)**: `Implementa el plan .ai/specs/qual-phase1-frontend-vitest-suite.md siguiendo SDD + TDD y las reglas de AGENTS.md.`
- **D2 (Code-Splitting Web)**: `Implementa el plan .ai/specs/qual-phase2-web-code-splitting-perf.md siguiendo SDD + TDD y las reglas de AGENTS.md.`

---

## 4. Invariantes Obligatorias (`AGENTS.md`)

- **Clean Architecture (7 proyectos)** + **ISP estricto** (prohibida `IDevice` monolítica).
- **Cero OIDs SNMP literales en `.cs`** (todo perfil/trap en `/profiles/*.json`).
- **Cero protocolos propietarios inventados** (confirmar documentación oficial antes de implementar B1 y el sub-hito Ember+ de B2).
- **Cero sockets ni `ITransport` en `Broadcast.Api`**.
- **Cierre obligatorio de cada fase**: `dotnet build`, `dotnet test` (0 warnings, 0 errores, 0 omitidas), `npm run build --prefix web` (y `npm test --prefix web` una vez implementado D1), más actualización de `.ai/CURRENT_STATE.md`, `.ai/MEMORY.md` y `.ai/sessions/`.
