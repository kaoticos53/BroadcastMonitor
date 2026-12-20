# Capítulo 6 — Sinópticos y Flujo de Señal

La pestaña **`Signal Flow`** (`TopologyView.tsx`) ofrece un editor interactivo de sinópticos construido con **`@xyflow/react`** en modo oscuro (`forceColorMode="dark"`), equipado con controles de zoom/encuadre (`Controls`) y minimapa (`MiniMap`). Cada equipo registrado aparece como un nodo arrastrable cuyo borde y estado de salud cambian en vivo según los eventos recibidos por SignalR.

---

## 6.1 Ejemplo visual de sinóptico de estudio (`Studio A MCR Lab`)

El siguiente diagrama refleja los 4 equipos del escenario `simulators/studio-a.json` junto con un nodo de monitorización SNMP de infraestructura:

```mermaid
flowchart LR
    VH["vh-40x40 (Videohub 40x40 SDI)"]
    SWP["swp-32x32 (Pro-Bel Sirius 32x32)"]
    NMOS["nmos-ip (NMOS ST 2110 8x8)"]
    TSL["tsl-mv-v5 (TSL UMD v5 Multiviewer)"]
    UPS["ups-mcr (SNMP UPS RFC 1628)"]

    VH -- "Tie Lines SDI" --> SWP
    SWP -- "SDI to IP Gateway" --> NMOS
    NMOS -- "Multiviewer Feeds" --> TSL
    VH -- "Tally Metadata" --> TSL
    UPS -. "Power Supervision (SNMP)" .-> VH
```

---

## 6.2 Semáforo de salud en tiempo real (`computeHealth`)

La leyenda **`Connected` / `Warning` / `Critical / Disconnected`** refleja exactamente las reglas de `computeHealth` evaluadas en el cliente a partir de `ConnectionState` y la lista de alarmas activas o reconocidas del dispositivo:

| Color / Estado | Condición exacta |
| :--- | :--- |
| **Rojo (`critical`)** | El equipo está en `Disconnected` o `Faulted`, **o** tiene al menos una alarma en estado `Active` con severidad `Critical`. |
| **Ámbar (`warning`)** | No cumple la condición roja, y está en `Connecting` / `Reconnecting`, **o** tiene alarmas `Warning` (`Active` o `Acked`), **o** tiene alarmas `Critical` ya reconocidas (`Acked`). |
| **Verde (`connected`)** | El equipo está `Connected` y no tiene alarmas `Active` ni `Acked` de severidad `Warning` o `Critical`. |

---

## 6.3 Operaciones del editor `Signal Flow Topology`

| Acción / Botón | Qué hace |
| :--- | :--- |
| **Arrastrar nodo** | Reposiciona el equipo en el lienzo (coordenadas `x`, `y`). |
| **Arrastrar conector derecho → izquierdo** | Crea un enlace de flujo de señal entre dos equipos. |
| **Doble clic en nodo o `Inspect Device`** | Selecciona el equipo y salta directamente a la vista `Operations`. |
| **`Remove Selected Link`** (o `Backspace`/`Delete`) | Elimina la conexión seleccionada. |
| **`Auto Arrange`** | Recoloca automáticamente los nodos en una cuadrícula ordenada. |
| **`Save Layout`** | Persiste nodos y enlaces en SQLite mediante `PUT /api/topology` (requiere rol `Admin`). |

---

## 6.4 Persistencia REST (`GET/PUT /api/topology`)

La disposición se guarda en la tabla SQLite `TopologyLayouts` como documento JSON validado en el servidor:

- Todos los nodos deben tener `DeviceId` no vacío y coordenadas numéricas **finitas** (`double.IsFinite(X)` y `double.IsFinite(Y)`).
- Todos los enlaces deben incluir `Id`, `SourceDeviceId` y `TargetDeviceId` no vacíos.
- Cada guardado correcto genera una entrada `TOPOLOGY_SAVE` en `AuditLogs` con el recuento de nodos y enlaces.

Ejemplo de payload `PUT /api/topology`:

```json
{
  "nodes": [
    { "deviceId": "vh-40x40", "x": 100, "y": 140 },
    { "deviceId": "swp-32x32", "x": 420, "y": 140 },
    { "deviceId": "nmos-ip", "x": 740, "y": 140 },
    { "deviceId": "tsl-mv-v5", "x": 740, "y": 340 }
  ],
  "edges": [
    {
      "id": "e-vh-swp",
      "sourceDeviceId": "vh-40x40",
      "targetDeviceId": "swp-32x32",
      "label": "Tie Lines SDI"
    }
  ]
}
```

---

Anterior: [05 — Matriz XY, Lock/Unlock, Salvos y Tally/UMD](05-matriz-xy.md) | [Índice](INDEX.md) | Siguiente: [07 — Alarmas, Telemetría e Históricos](07-alarmas-historicos.md)
