# Capítulo 3 — Interfaz Web de Operación

El frontend (`web/`) está construido con **React 19**, **TypeScript**, **Vite** y `@microsoft/signalr`. Mantiene una única conexión persistente contra `/hubs/monitoring` en `App.tsx`, de modo que el estado de equipos, alarmas, crosspoints, inventario y tallies se actualiza en tiempo real sin cambiar de pestaña ni recargar la página.

---

## 3.1 Estructura general de la pantalla

```mermaid
flowchart TD
    BAR["StatusBar (SignalR, Alarmas activas, Last event, Usuario/Rol, Refresh)"]
    TABS["Navegacion principal (Operations / Signal Flow / Audit Log)"]
    SIDE["DeviceList (Devices N, Manage, + Quick, badges ConnectionState)"]

    BAR --> TABS
    TABS --> OP["Vista Operations"]
    TABS --> TOPO["Vista Signal Flow (TopologyView)"]
    TABS --> AUDIT["Vista Audit Log (AuditLogPanel)"]

    OP --> SIDE
    OP --> PARAMS["ParametersPanel (TelemetryProvider)"]
    OP --> DETAIL["DeviceDetailPanel (Telemetry Charts / Alarm History)"]
    OP --> MATRIX["RouterMatrixPanel (si RouterControl)"]
    OP --> SALVO["SalvoPanel (Routing Salvos)"]
    OP --> TALLY["TallyDisplayPanel (si TallyDisplay)"]
    OP --> ALARMS["AlarmConsole (Filtros y ACK)"]

    SIDE -. "Boton Manage" .-> CFG["Modal DeviceConfigModal"]
    BAR -. "Boton Sign In" .-> LOGIN["Modal LoginModal"]
```

---

## 3.2 Barra superior (`StatusBar`)

Siempre visible en la parte superior, muestra de izquierda a derecha:

- **Identidad**: `BroadcastMonitor` y subtítulo `MCR Control & Real-Time Telemetry`.
- **Estado de SignalR**: indicador dinámico con los textos `SignalR Connected`, `SignalR Connecting…`, `SignalR Reconnecting…` o `SignalR Disconnected`.
- **Resumen de alarmas**: `Active Alarms:` con el contador en tiempo real.
- **Último evento recibido**: `Last event:` para confirmar visualmente la actividad del bus.
- **Control de sesión** (cuando `Auth:Enabled` es `true`): botón `Sign In` o pill con usuario y rol actual (`Viewer`, `Operator`, `Admin`) junto a `Sign Out`.
- **Sincronización manual**: botón `Refresh` para recargar snapshot completo de dispositivos, alarmas y parámetros desde la API REST.

---

## 3.3 Navegación por pestañas

El selector principal permite alternar entre tres vistas:

1. **`Operations`**: consola diaria de monitorización y control con lista de dispositivos, parámetros, gráficas, matriz XY, salvos, tallies y consola de alarmas.
2. **`Signal Flow`**: editor visual de topología y sinópticos basado en `@xyflow/react` (detallado en el [Capítulo 6](06-sinopticos.md)).
3. **`Audit Log`**: registro de auditoría de operaciones de control, configuración y accesos con filtros por acción y actor (`AuditLogPanel`, detallado en el [Capítulo 9](09-mantenimiento-y-anexos.md)).

---

## 3.4 Barra lateral de dispositivos (`DeviceList`)

Encabezada por `Devices (N)`, concentra dos acciones de alta:

- **`Manage`**: abre `DeviceConfigModal`, conectado al CRUD persistente en SQLite (`/api/config/devices`) y gestionado en caliente por `DeviceManagerService` (recomendado para cualquier equipo real o simulador).
- **`+ Quick`**: alta rápida directa mediante `POST /api/devices` (útil para registrar rápidamente una ficha sin crear configuración de driver).

Cada tarjeta de equipo muestra:
- Nombre, identificador, protocolo y endpoint.
- Badge de `ConnectionState`: `Connected`, `Connecting`, `Reconnecting`, `Disconnected` o `Faulted`.
- Etiquetas con las capacidades reales reportadas por el backend (`TelemetryProvider`, `AlarmSource`, `RouterControl`, `RouterLockControl`, `TallyDisplay`).

Al hacer clic en un dispositivo, los paneles centrales de `Operations` cargan inmediatamente sus datos y se adaptan a sus capacidades.

---

## 3.5 Paneles dinámicos en `Operations`

| Panel | Cuándo se muestra | Función principal |
| :--- | :--- | :--- |
| **`ParametersPanel`** (`Telemetry Parameters`) | Equipos con telemetría / parámetros | Lista de valores actuales (texto, numérico, enumeración, unidad) y botón **`Poll Now`** para forzar lectura en `ITelemetryProvider`. |
| **`DeviceDetailPanel`** (`Device Detail & History`) | Al seleccionar un dispositivo | Dos pestañas: **`Telemetry Charts`** (gráficas `recharts` de `15m`, `1h`, `24h`) y **`Alarm History`** (últimas 100 transiciones). |
| **`RouterMatrixPanel`** (`Router Matrix Control`) | Solo si el equipo tiene `RouterControl` | Vistas **`XY Matrix`** y **`Table`**, filtros rápidos (`Filter inputs…`, `Filter outputs…`), *Take* con un clic y botones **`Lock`**/`**Unlock**` (solo si además tiene `RouterLockControl`). |
| **`SalvoPanel`** (`Routing Salvos (Macros)`) | Siempre disponible en `Operations` | Creación, edición, borrado y ejecución de salvos multi-equipo persistidos en SQLite. |
| **`TallyDisplayPanel`** (`Tally / UMD Displays`) | Solo si el equipo tiene `TallyDisplay` | Lectura (`Load`) y envío (`Send UMD`) de textos y tallies (`Off`, `Red`, `Green`, `Amber`) por `Screen` e `Index`. |
| **`AlarmConsole`** (`Alarm Console (N)`) | Siempre visible en `Operations` | Tabla de alarmas con filtros (`All`, `Active`, `Acked`, `Cleared`), casilla `Selected device only` y botón **`ACK`**. |

---

## 3.6 Vistas modales y auxiliares

- **`DeviceConfigModal`**: formulario para crear, editar y eliminar configuraciones persistentes (`DriverType`, `Host`, `Port`, `Enabled`, `ProfilePath` con selector alimentado por `/api/config/profiles` y `SettingsJson`). Detallado en el [Capítulo 4](04-configuracion-equipos.md).
- **`LoginModal`** (`Sign In to BroadcastMonitor`): solicita `Username` y `Password` cuando el backend tiene `Auth:Enabled: true` y el usuario no está autenticado. El token JWT se envía en cabecera `Authorization: Bearer` y como `?access_token=` en la conexión SignalR.
- **`AuditLogPanel`** (`Audit Log`): permite filtrar por acción (`Filter action (e.g. ROUTE_TAKE)`), por usuario (`Filter actor`) y recargar con `Refresh`.

> **Permisos en UI**: aunque la vista muestre controles de operación o administración, el backend aplica las políticas RBAC (`Viewer`, `Operator`, `Admin`) en cada endpoint REST y en `/hubs/monitoring`. Si el usuario no tiene permiso suficiente, la API responde `401 Unauthorized` o `403 Forbidden`.

---

Anterior: [02 — Instalación y Despliegue](02-instalacion.md) | [Índice](INDEX.md) | Siguiente: [04 — Configuración de Equipos y Drivers](04-configuracion-equipos.md)
