# Capítulo 6 — Sinópticos y Flujo de Señal

La pestaña **`Signal Flow`** (`TopologyView.tsx`) ofrece un editor interactivo de sinópticos construido con **`@xyflow/react`** en modo oscuro (`forceColorMode="dark"`), equipado con controles de zoom/encuadre (`Controls`), minimapa (`MiniMap`) e inspector lateral desplegable (`TopologyInspector.tsx`). Soporta múltiples vistas por sala, enlaces tipados por señal y puerto, nodos virtuales/zonas, trazado *end-to-end*, propagación de fallos aguas abajo y operación rápida (*Quick Route & Lock*).

---

## 6.1 Ejemplo visual de sinóptico de estudio (`Studio A MCR Lab`)

```mermaid
flowchart LR
    CAM1["CAM 1 (VirtualSource)"]
    VH["vh-40x40 (Videohub 40x40 SDI)"]
    SWP["swp-32x32 (Pro-Bel Sirius 32x32)"]
    NMOS["nmos-ip (NMOS ST 2110 8x8)"]
    TSL["tsl-mv-v5 (TSL UMD v5 Multiviewer)"]
    UPS["ups-mcr (SNMP UPS RFC 1628)"]

    CAM1 -- "SDI · O0→I0" --> VH
    VH -- "Tie Lines SDI" --> SWP
    SWP -- "SDI to IP Gateway (ST 2110)" --> NMOS
    NMOS -- "Multiviewer Feeds (Tally)" --> TSL
    UPS -. "Power Supervision (Power)" .-> VH
```

---

## 6.2 Tipos de señal y nodos

| Tipo de señal (`SignalType`) | Uso recomendado | Estilo visual |
| :--- | :--- | :--- |
| **`Sdi`** | Enlaces de vídeo SDI / tie-lines | Azul sólido |
| **`St2110`** | Flujos IP SMPTE ST 2110 | Cian sólido |
| **`Audio`** | Audio analógico/AES/MADI | Verde sólido |
| **`Tally`** | Metadatos TSL UMD / Tally | Coral discontinuo |
| **`Control`** | Enlaces de gestión/control (no propagan fallo de señal) | Gris punteado |
| **`Power`** | Alimentación UPS/PDU (propaga fallo total al equipo destino) | Ámbar discontinuo |
| **`Reference`** | Genlock / PTP / Word Clock (propaga fallo total) | Violeta discontinuo |
| **`Generic`** | Enlaces genéricos o heredados | Gris sólido |

Tipos de nodo (`TopologyNodeKind`):
- **`Device`**: equipo real monitorizado con **un conector individual por cada entrada (izquierda) y salida (derecha)** real descubierta en matrices (`RouterControl`, p. ej. 8×8, 32×32 o 40×40) y por cada entrada UMD en multiviewers (`TallyDisplay`), además de conectores de nivel de equipo en la cabecera para enlaces `Power`/`Control`/`Generic`. También muestra overlays en vivo (rutas activas/candados `xpt`/`🔒`, LEDs Tally `Red`/`Green`/`Amber` y hasta 2 KPIs numéricos).
- **`VirtualSource` / `VirtualDestination`**: fuentes o destinos externos no monitorizados (p. ej. cámaras o TX).
- **`Group`**: zona lógica visual (p. ej. `Studio A`, `MCR`).

---

## 6.3 Semáforo de salud e impacto de fallos

| Estado visual | Condición |
| :--- | :--- |
| **Verde (`connected`)** | Equipo `Connected` sin alarmas `Warning`/`Critical` activas ni reconocidas. |
| **Ámbar (`warning`)** | `Connecting`/`Reconnecting`, alarmas `Warning` o `Critical` en estado `Acked`. |
| **Rojo (`critical` / `Root Cause`)** | `Disconnected`/`Faulted` o alarma `Active` con severidad `Critical`. |
| **Borde discontinuo (`Upstream Fault`)** | Nodo impactado aguas abajo por una causa raíz (vía señal, `Power` o `Reference`). |

El botón **`Impact: On/Off`** activa o desactiva la propagación visual de fallos. El botón **`Trace Mode`** resalta la cadena completa *upstream/downstream* al hacer clic en cualquier nodo o enlace, mostrando el detalle de saltos y puertos en el inspector.

---

## 6.4 Operaciones del editor `Signal Flow Topology`

| Acción / Botón | Qué hace |
| :--- | :--- |
| **Selector de vista / `+ View` / `Delete View`** | Gestiona múltiples sinópticos en SQLite (`default` no puede borrarse). |
| **`+ Src` / `+ Dst` / `+ Group`** | Añade nodos virtuales o zonas al lienzo (solo rol `Admin`). |
| **Inspector lateral** | Edita `Label`, `SignalType`, `Level` y puertos `Source`/`Target` con etiquetas reales; permite **`Quick Route`** y **`Lock/Unlock`** para roles `Operator`/`Admin`. |
| **`Auto Layout (L→R)`** | Organiza los nodos en capas izquierda → derecha evitando ciclos. |
| **`Export` / `Import`** | Exporta o importa el sinóptico actual como archivo JSON. |
| **`Save Layout`** | Persiste en SQLite y difunde `TopologyUpdated` por SignalR a otros clientes (rol `Admin`). |

---

## 6.5 Persistencia REST y sincronización SignalR

- `GET/PUT /api/topology` — compatibilidad directa con la vista `"default"`.
- `GET /api/topologies` (`Viewer`) — lista de vistas guardadas (`TopologySummary`).
- `GET/PUT/DELETE /api/topologies/{topologyId}` (`Viewer` / `Admin`) — CRUD multi-vista (slug `^[a-zA-Z0-9_-]{1,64}$`, índices de puerto `>= 0`, `TOPOLOGY_SAVE`/`TOPOLOGY_DELETE` en `AuditLogs`).
- `GET /api/topology/live-state` (`Viewer`) — snapshot agregado de `ports`, `crosspoints`, `tallies` y `parameters`.
- Evento SignalR **`TopologyUpdated`**: notifica en tiempo real a otros navegadores abiertos para recargar automáticamente (o mostrar un aviso no destructivo si hay cambios locales sin guardar).

---

Anterior: [05 — Matriz XY, Lock/Unlock, Salvos y Tally/UMD](05-matriz-xy.md) | [Índice](INDEX.md) | Siguiente: [07 — Alarmas, Telemetría e Históricos](07-alarmas-historicos.md)
