# Spec: Parser SMIv1/SMIv2 (.mib / .my) y Generador de Perfiles SNMP

- **Slug**: `snmp-mib-importer`
- **Estado**: `done`
- **Fecha**: `2026-12-24`

## 1. Objetivo y No-Objetivos
- **Objetivo**:
  - Parsear ficheros `.mib` / `.my` (SMIv1/SMIv2) de forma 100 % pura en `Broadcast.Protocols/Snmp/MibParser.cs`, extrayendo árboles de OIDs, tipos de datos, `enumMap`, unidades, tablas (`Walk`) vs escalares (`Get`) y `NOTIFICATION-TYPE`/`TRAP-TYPE`.
  - Exponer `POST /api/config/mibs/parse` y `PUT /api/config/profiles/{profileId}` en `ConfigEndpoints.cs` para compilar los MIBs a perfiles JSON en `/profiles` (cumpliendo `AGENTS.md`: cero OIDs de equipos hardcodeados en C#).
  - Crear el asistente `MibImporterModal.tsx` accesible desde `DeviceConfigModal.tsx` para importar `.mib`, filtrar variables/traps, configurar reglas de alarma/puerto y guardar el perfil JSON.
- **No-objetivos**:
  - No se añaden librerías externas de compilación MIB; el parser SMIv1/SMIv2 es puro BCL.

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `Broadcast.Protocols` | `Snmp/MibModels.cs`, `Snmp/MibParser.cs` (100 % puros, sin E/S). | Sí |
| `Broadcast.Infrastructure` | `SnmpProfileLoader.SaveProfileAsync`. | Sí |
| `Broadcast.Api` | `MibFilePayload`/`ParseMibsRequest` en `ApiDtos.cs`; `POST /api/config/mibs/parse` y `PUT /api/config/profiles/{profileId}` en `ConfigEndpoints.cs`. | Sí |
| `web/` | `MibImporterModal.tsx`, `apiClient.parseMibs` / `saveSnmpProfile`, botón `Importar MIB…` en `DeviceConfigModal.tsx`. | Sí |

## 3. Plan TDD
- [ ] `MibParserAndApiTests.cs`: parseo de escalares, enums, columnas de tabla (`Walk`), `NOTIFICATION-TYPE`, multi-fichero y endpoints `POST /api/config/mibs/parse` + `PUT /api/config/profiles/{id}`.
- [ ] `MibImporterModal.test.tsx`: carga de `.mib`, selección de variables/traps y guardado de perfil JSON.
