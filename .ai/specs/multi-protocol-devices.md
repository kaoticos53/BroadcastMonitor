# Spec: Equipos Multi-Protocolo (Control Principal + SNMP Auxiliar + Protocolos por Puerto)

- **Slug**: `multi-protocol-devices`
- **Estado**: `done`
- **Fecha**: `2026-12-24`

## 1. Objetivo y No-Objetivos
- **Objetivo**:
  - Permitir que cualquier equipo (`Videohub`, `Swp08`, `Prtp`, `TslUmd`, `HyperDeck`, `Nmos`, `EmberPlus`, etc.) pueda llevar además un **Perfil SNMP de Estatus/Alarmas (`ProfilePath`)** generado o no desde `.mib`, ejecutando un `SnmpGenericDriver` auxiliar sobre el mismo `Device.Id`.
  - Permitir asignar **múltiples protocolos simultáneos en puertos Ethernet** (`EthernetControl`) y protocolo único en puertos serie (`Rs422`/`Rs232`) por instancia de equipo en `DeviceConfigModal.tsx`, respetándolos en la validación y asignación de cables de Signal Flow (`TopologyView.tsx` / `TopologyInspector.tsx`).
- **No-objetivos**:
  - No se cambia la tabla SQLite `DeviceConfigurations` (los campos `snmpPort`, `snmpCommunity` y `portProtocols` se almacenan limpiamente dentro de `SettingsJson`, manteniendo retrocompatibilidad total).

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Contracts` | `IDriverFactory.CreateAuxiliarySnmpDriver` con implementación por defecto `=> null`. | Sí |
| `Broadcast.Infrastructure` | `DriverFactory.CreateAuxiliarySnmpDriver` creando `SnmpGenericDriver` auxiliar sobre `Device.Id`. | Sí |
| `Broadcast.Api` | `DeviceManagerService` gestiona el ciclo de vida del driver auxiliar SNMP junto al principal. | Sí |
| `web/` | `DeviceConfigModal.tsx` (SNMP opcional en todos los drivers + selector multi-protocolo Ethernet/Serie por puerto), `TopologyView.tsx`/`TopologyInspector.tsx`. | Sí |
