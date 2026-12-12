# Análisis de cumplimiento AC-01..AC-10

## Resumen por criterio

| AC | Estado | Archivo(s) clave | Notas |
|---|---|---|---|
| **AC-01** | ❌ Faltante | — | No hay tests de compilación; `Factory.Agents` no tiene código fuente (7 agents registrados en DI pero inexistentes) |
| **AC-02** | ❌ Faltante | `Factory.CLI\Program.cs` | No existen comandos CLI (`InitCommand`, `SpecCommand`, etc.); `CommandRegistrar` registra tipos que no existen |
| **AC-03** | ❌ Faltante | `SqliteStateStore.cs` | `init` no implementado; DB se crea en `SqliteStateStore` pero no hay comando `init` ni tests `InitCommandTests` |
| **AC-04** | 🟡 Parcial | `SpecPhaseRunner.cs`, `Spec.cs` | Runner existe y usa `IAgent` (inexistente); modo offline no implementado en runner; `SpecAgent` faltante |
| **AC-05** | 🟡 Parcial | `PlanPhaseRunner.cs`, `Plan.cs` | Runner existe pero `PlanAgent` faltante; `traceability.json` no se genera sin agent |
| **AC-06** | ✅ Cumplido | `AdversarialReviewEngine.cs`, `OfflineReview.cs`, `ReviewReconciler.cs` | Review adversarial completo con 6 reviewers, 3 skeptics, dedup, veredicto, worklist; tests pasan |
| **AC-07** | ✅ Cumplido | `VerifyPhaseRunner.cs`, `Verify.cs` | Ejecuta scripts con timeout, escribe `test-results.json`/`gaps.json`; captura exit code, stdout/stderr, duración |
| **AC-08** | 🟡 Parcial | `ShipPhaseRunner.cs`, `LearnPhaseRunner.cs` | Runners existen pero `ShipAgent`/`LearnAgent` faltantes; integraciones GitHub/Linear requieren claves (no offline completo) |
| **AC-09** | 🟡 Parcial | `policies/*.rego`, `BuiltInPolicyEngine.cs` | Policies Rego existen; motor built-in deniega por defecto; falta `opa test` en CI y tests de policies |
| **AC-10** | ❌ Faltante | — | `demo --reset` no implementado (no hay comandos CLI); pipeline completo no ejecutable end-to-end |

## Stubs / NotImplementedException

- **Factory.Agents**: Proyecto vacío — 7 agents (`SpecAgent`, `PlanAgent`, `BuildAgent`, `ReviewAgent`, `VerifyAgent`, `ShipAgent`, `LearnAgent`) registrados en DI pero **no existen archivos .cs**
- **Factory.CLI\Commands**: Carpeta inexistente — 10 comandos registrados (`InitCommand`, `SpecCommand`, `PlanCommand`, `BuildCommand`, `ReviewCommand`, `VerifyCommand`, `ShipCommand`, `LearnCommand`, `RunCommand`, `ResumeCommand`, `StatusCommand`) **no implementados**
- **NullPolicyEngine** (Program.cs:93-97): Implementación stub que siempre permite (`return true`)

## Archivos .cs con < 15 líneas

| Archivo | Líneas | Tipo |
|---|---|---|
| `Factory.Core\Abstractions\IPolicyEngine.cs` | 14 | Interfaz |

## Observaciones críticas

1. **Pipeline no ejecutable**: Faltan **todos los comandos CLI** y **todos los agents**. El motor de orquestación (`PipelineEngine`, phase runners) existe pero no se puede invocar.
2. **Review y Verify son los únicos componentes completos**: Tienen implementación real, tests que pasan y modo offline funcional (`OfflineReview`).
3. **Ship/Learn dependen de integraciones externas** (GitHub, Linear) que requieren claves; no hay modo offline completo para AC-08/AC-10.
4. **AC-01 no verificable**: Sin agents ni comandos, la solución no compila end-to-end (referencias a tipos inexistentes).