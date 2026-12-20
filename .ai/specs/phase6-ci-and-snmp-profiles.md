# Spec: CI/CD (GitHub Actions) y perfiles SNMP estándar IETF RFC

- **Slug**: `phase6-ci-and-snmp-profiles`
- **Estado**: `done`
- **Fecha**: `2026-12-20`

## 1. Objetivo y No-Objetivos
- **Objetivo**: Automatizar la verificación continua (`dotnet build`, `dotnet test`, `npm ci && npm run build`, builds Docker) en GitHub Actions y añadir 3 perfiles SNMP declarativos basados exclusivamente en MIBs estándar públicas IETF RFC (`ups-rfc1628.json`, `switch-ifmib.json`, `host-resources-rfc2790.json`).
- **No-objetivos**:
  - Sin OIDs SNMP literales en C#.
  - Sin drivers propietarios sin especificación oficial aportada.

## 2. Impacto en Capas (Clean Architecture / SOLID)
| Capa | Cambios previstos | Dependencias respetadas |
| :--- | :--- | :--- |
| `src/*` | Sin cambios. | Sí |
| `.github/workflows/` | Nuevo `ci.yml` (`build-and-test` + `docker-build`). | Sí |
| `profiles/` | `ups-rfc1628.json`, `switch-ifmib.json`, `host-resources-rfc2790.json`. | Sí |
| `tests/Broadcast.Tests` | Nuevo test `AllBuiltInProfiles_ParseRoundTripAndEvaluateStandardRfcAlarms` en `SnmpProfileTests.cs`. | Sí (sin OIDs literales en C#) |
| `docs/` & `README.md` | Actualizar `docs/DRIVERS_BACKLOG.md` y `README.md`. | Sí |

## 3. Contratos, DTOs o Esquema Declarativo
- Todos los perfiles siguen el esquema declarativo `metrics` (`get`/`walk`, `scale`, `enumMap`, `alarmRule`) ya soportado por `SnmpProfileParser` y `SnmpGenericDriver`.
- Confirmar: sin `IDevice` monolítica, sin OIDs SNMP literales en `.cs`, sin sockets/`ITransport` en `Broadcast.Api`.

## 4. Plan TDD (Red → Green → Refactor)
- [x] Validar carga, roundtrip y evaluación de reglas de alarma de todos los perfiles en `profiles/` mediante `SnmpProfileTests`.
- [x] Confirmar `dotnet build`, `dotnet test` y `npm run build` en verde y 0 OIDs literales `1.3.6.1` en `.cs`.

## 5. Criterios de Aceptación
- [x] `.github/workflows/ci.yml` compila y testea .NET 10, React/Vite y las dos imágenes Docker.
- [x] Los 5 perfiles en `profiles/` pasan validación estricta de `SnmpProfileParser`.
- [x] `dotnet build`, `dotnet test` y `npm run build` finalizan con código 0 y 0 advertencias.
