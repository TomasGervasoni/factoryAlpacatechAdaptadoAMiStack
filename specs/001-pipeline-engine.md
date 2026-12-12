# SPEC 001 — Pipeline Engine de Seniority Factory

| Campo | Valor |
|---|---|
| **Título** | Pipeline Engine: orquestación trazable de features |
| **Feature ID** | `feat-001-pipeline-engine` |
| **Estado** | Implementado — Sprint 0 |
| **Autor** | Equipo Seniority Factory |
| **Fecha** | 2026-12-12 |
| **Fase** | Sprint 0 / MVP |
| **Superficie** | CLI `factory` + SQLite + artefactos en `docs/factory/` |
| **Modo demo** | `--offline` determinista, sin claves |

> Esta spec es dogfooding: describe el motor que usamos para especificar, construir y revisar features. Los criterios de aceptación son ejecutables y alimentan el `criteria.json` de la propia feature.

## 1. Problema y oportunidad

Hoy el trabajo de una feature queda repartido entre tickets, chats, ramas, PRs y la cabeza de quien la ejecutó. Eso produce tres fallas recurrentes:

1. **Pérdida de trazabilidad**: no queda claro qué requisito cubre qué tarea ni qué evidencia respalda el merge.
2. **Review inconsistente**: cada revisor mira cosas distintas, con severidades inventadas en el momento y sin deduplicación entre hallazgos.
3. **Verificación débil**: “funciona en mi máquina” reemplaza criterios ejecutables, timeouts y evidencia reproducible.

La oportunidad es convertir el ciclo ticket → spec → plan → build → review → verify → ship → learn en un pipeline con artefactos versionados, estados persistentes y una única corrección posterior al merge. El mismo motor que usamos para Enlatado debe poder especificarse a sí mismo: de ahí este dogfooding.

## 2. Goal

Construir el `Pipeline Engine` de la Factory con estas capacidades medibles:

- Orquestar las siete fases del ciclo con una máquina de estados persistida en SQLite y reanudación por fase.
- Producir artefactos canónicos por feature en `docs/factory/<feature-id>/`, con nombres estables y escritura atómica.
- Ejecutar review adversarial con 6 reviewers, 3 skeptics, deduplicación, veredicto y worklist priorizada.
- Ejecutar criterios de aceptación como subprocesos con timeout, registrando exit code, stdout/stderr y duración.
- Ofrecer un modo `--offline` determinista, sin claves ni red, que permita demo y CI reproducibles.
- Bloquear el ship cuando no hay evidencia suficiente: 0 blockers, concerns resueltos o aceptados, verify `passed` y QA notes.
- Dejar preparado el terreno para policies OPA, Roslyn, PR real en GitHub, Linear y OpenTelemetry sin acoplarlos al núcleo.

## 3. Non-goals

Quedan explícitamente fuera del Sprint 0:

- **OPA embebido en la CLI**: las policies viven en `policies/` y se evalúan con OPA CLI/CI; el enforcement embebido es roadmap.
- **Roslyn analyzers**: el análisis semántico de C# es roadmap; el review trabaja sobre diff, spec, criterios y contexto.
- **Creación real de PR en GitHub y sincronización con Linear**: `ship` genera `pr.md` y `qa-notes.md`; publicar el PR y comentar el ticket es roadmap.
- **Builders con worktrees**: el build paralelo de Sprint 0 opera sobre el working tree; el aislamiento por worktree es roadmap.
- **Frontend TypeScript de Enlatado**: el producto Enlatado se integra después; este pipeline no implementa su UI.
- **OpenTelemetry**: la telemetría es local (SQLite + stdout); exportar trazas OTel es roadmap.
- **Auto-merge y autonomía total**: el humano aprueba el plan, triagea hallazgos y autoriza el merge.
- **Multi-repo / multi-tenant de la Factory**: una instalación atiende un repo y una DB local.

## 4. Personas

| Persona | Necesidad principal | Éxito |
|---|---|---|
| **Dev full-time de Enlatado** | Convertir un ticket en cambios revisados sin perder contexto ni evidencia | Corre el pipeline, entiende cada artefacto y llega al PR con QA notes listas |
| **Reviewer humano** | Revisar pocas cosas, bien priorizadas y con evidencia | Lee `review.md`, entiende blockers/concerns y decide sin reconstruir el análisis |
| **Operador / release manager** | Repetir demo, diagnosticar corridas y resguardar secretos | `demo --reset` corre en menos de 60 s y `status` explica dónde reanudar |

## 5. User stories

- **US-01** — Como dev quiero correr `factory demo --reset` sin claves para entender el pipeline completo y sus artefactos en menos de 5 minutos.
- **US-02** — Como dev quiero reanudar una feature fallida desde su fase actual sin duplicar artefactos ni perder la evidencia anterior.
- **US-03** — Como reviewer quiero que los hallazgos estén deduplicados, con severidad y veredicto adversarial, para decidir rápido qué bloquea el merge.
- **US-04** — Como operador quiero que `verify` ejecute criterios reales con timeout y deje `test-results.json` y `gaps.json` para auditar el resultado.
- **US-05** — Como responsable de calidad quiero que el gate de merge se pueda evaluar como policy Rego y que deniegue por defecto.

## 6. Criterios de aceptación ejecutables

Todos los scripts se ejecutan desde la raíz del repo, reciben timeout en segundos y deben devolver exit code `0`. En `criteria.json` se persisten con `id`, `description`, `type`, `script`, `timeout_seconds` y `environment`.

| ID | Descripción | Tipo | Script propuesto | Timeout |
|---|---|---|---|---|
| **AC-01** | La solución completa compila en Release sin warnings tratados como error | unit | `dotnet build Factory.sln -c Release` | 300 s |
| **AC-02** | La CLI expone ayuda y contrato de comandos sin excepciones | integration | `dotnet run --project src/Factory.CLI -c Release --no-build -- --help` | 30 s |
| **AC-03** | `init` es idempotente: crea `data/`, `docs/factory/`, `factory.json` si falta y migra SQLite sin duplicar tablas | integration | `dotnet test tests/Factory.Core.Tests --filter "FullyQualifiedName~InitCommandTests"` | 120 s |
| **AC-04** | `spec` offline genera `spec.md`, `criteria.json` y `context.json` válidos y deterministas | integration | `dotnet test tests/Factory.Core.Tests --filter "FullyQualifiedName~SpecPhaseTests"` | 120 s |
| **AC-05** | `plan` offline genera `plan.md`, `tasks.json` y `traceability.json` que cubren todos los AC | integration | `dotnet test tests/Factory.Core.Tests --filter "FullyQualifiedName~PlanPhaseTests"` | 120 s |
| **AC-06** | Review adversarial deduplica hallazgos, aplica severidad y produce veredicto y worklist | integration | `dotnet test tests/Factory.Review.Tests --filter "FullyQualifiedName~AdversarialReviewTests"` | 180 s |
| **AC-07** | Verify ejecuta scripts con timeout y escribe `test-results.json` y `gaps.json` ante pass y fail | integration | `dotnet test tests/Factory.Verify.Tests --filter "FullyQualifiedName~VerifyRunnerTests"` | 180 s |
| **AC-08** | Ship y learn offline generan `pr.md`, `qa-notes.md`, `learning.json`, `patterns/*.md` y `regression/*.md` | integration | `dotnet test tests/Factory.Core.Tests --filter "FullyQualifiedName~ShipLearnOfflineTests"` | 120 s |
| **AC-09** | Las policies Rego son válidas y deniegan por defecto merge sin evidencia, push a main y ejecución de shell | security | `opa test policies/ -v` | 60 s |
| **AC-10** | `demo --reset` completa el pipeline offline y todos sus artefactos en menos de 60 s | performance | `dotnet run --project src/Factory.CLI -c Release --no-build -- demo --reset` | 120 s |

**Notas de aceptación**

- AC-01 debe correr con `TreatWarningsAsErrors=true`; un warning de compilación es un fallo, no una advertencia.
- AC-02 valida que `--help` liste los comandos del Sprint 0 y que `--version` no requiera DB ni claves.
- AC-04 y AC-05 comparan hashes de artefactos en dos corridas offline con la misma entrada; deben ser idénticos salvo timestamps declarados como no deterministas.
- AC-06 verifica deduplicación por archivo/línea/categoría, tres skeptics y tie-breaker de Claude ante empate.
- AC-07 cubre un criterio que pasa, uno que falla y uno que excede timeout; el proceso debe terminar y dejar evidencia.
- AC-09 requiere OPA 1.x disponible en CI; en local es opcional y no bloquea el modo demo.
- AC-10 se mide en caliente, con la solución ya compilada; el límite duro de aceptación es 60 s y el timeout del runner es 120 s.

## 7. Contrato funcional

### 7.1 Fases y comandos

| Fase | Comando | Artefactos que escribe | API | Offline |
|---|---|---|---|---|
| **spec** | `factory spec <ticket> --title "<titulo>" [--id <feature-id>] [--offline]` | `spec.md`, `criteria.json`, `context.json` | Sí, salvo `--offline` | Sí |
| **plan** | `factory plan <feature-id> [--offline]` | `plan.md`, `tasks.json`, `traceability.json` | Sí, salvo `--offline` | Sí |
| **build** | `factory build <feature-id> [--execute] [--max-parallel N]` | `build-plan.json`; con `--execute`, cambios en el working tree | Sí con `--execute` | No |
| **review** | `factory review <feature-id> [--diff <archivo.patch>] [--offline] [--input <review-input.json>]` | `review-input.json`, `unified_findings.json`, `adversarial_verdict.json`, `worklist.json`, `review.json`, `review.md` | Sí, salvo `--offline`/`--input` | Sí |
| **verify** | `factory verify <feature-id> [--dry-run]` | `test-results.json`, `gaps.json` | No | N/A (siempre local) |
| **ship** | `factory ship <feature-id> [--offline]` | `pr.md`, `qa-notes.md` | Sí, salvo `--offline` | Sí |
| **learn** | `factory learn <feature-id> [--offline]` | `learning.json`, `patterns/*.md`, `regression/*.md` | Sí, salvo `--offline` | Sí |

Comandos de soporte: `factory init [--force]`, `factory status [feature-id]`, `factory demo [--reset]`, `factory --help`, `factory --version`.

### 7.2 Estados y máquina de estados

La fase actual (`RunPhase`) y el estado de la corrida (`RunStatus`) son dimensiones distintas:

- `RunPhase`: `Spec | Plan | Build | Review | Verify | Ship | Learn | Completed | Failed`.
- `RunStatus`: `Pending | Running | Completed | Failed | Cancelled`.

```text
Pending
  └─> Running(Spec) ─> Running(Plan) ─> Running(Build) ─> Running(Review)
        ─> Running(Verify) ─> Running(Ship) ─> Running(Learn) ─> Completed
                                 │
                                 └─ fallo en cualquier fase ─> Failed
                                                              │
                                                              └─ reanudar: Running(<fase fallida>)
Cancelled: solo por acción explícita del operador; no se reanuda, se inicia una corrida nueva.
```

Reglas de transición:

1. No se puede saltar una fase hacia adelante; sí se puede reintentar la fase fallida.
2. `review` requiere `plan` completado; `verify` requiere `review` completado; `ship` requiere `verify` con `all_passed=true`.
3. `ship` no avanza si el gate de merge deniega, aunque existan artefactos previos.
4. `learn` corre una sola vez por feature y registra una corrección única; no reabre fases anteriores.
5. `status` es la fuente de verdad para saber la próxima fase; no se infiere por existencia de archivos.

### 7.3 Artefactos

Todo vive bajo `docs/factory/<feature-id>/`:

```text
spec.md  criteria.json  context.json
plan.md  tasks.json  traceability.json
build-plan.json
review-input.json  unified_findings.json  adversarial_verdict.json
worklist.json  review.json  review.md
test-results.json  gaps.json
pr.md  qa-notes.md
learning.json  patterns/*.md  regression/*.md
```

Los artefactos son la evidencia primaria. SQLite guarda estado, relaciones y métricas; no reemplaza a los archivos. `criteria.json` es la entrada ejecutable de `verify`, y `traceability.json` vincula cada criterio con una o más tareas del plan.

### 7.4 Reanudación e idempotencia

- Un `feature_id` es único y estable; `spec --id` permite fijarlo, si no se deriva del ticket.
- Cada fase escribe de forma atómica: archivo temporal en el mismo directorio y rename final. Nunca se deja un JSON a medio escribir.
- Reejecutar una fase completada con la misma entrada es un no-op verificable: se reutiliza el artefacto si su hash coincide; si la entrada cambió, se reemplaza y se registra un nuevo evento de fase.
- Reanudar no borra artefactos de fases anteriores. Un fallo en `verify` conserva `review.json` y el resto de la evidencia.
- La DB aplica upsert por `(feature_id, phase)` para eventos y por `(feature_id, criterion_id)` para criterios; no se duplican filas al reintentar.
- `demo --reset` solo reinicia la feature de demo; no toca features reales ni borra el resto de la DB.

### 7.5 Modo offline

- `--offline` no realiza llamadas de red ni requiere `NVIDIA_API_KEY`, `ANTHROPIC_API_KEY` u `OPENAI_API_KEY`.
- Usa plantillas y fixtures versionados; los campos que normalmente produce un modelo se marcan con `source: "offline"` en los metadatos.
- La misma entrada produce el mismo conjunto de artefactos (salvo timestamps y duración), lo que habilita demo y CI.
- `review --offline` puede consumir `--input <review-input.json>` con hallazgos precalculados; sin `--input`, usa el fixture adversarial determinista.
- `demo` orquesta todas las fases en modo offline y no debe intentar resolver claves ni contactar APIs.

### 7.6 Errores y códigos de salida

| Código | Significado | Acción esperada |
|---|---|---|
| `0` | Fase o comando completado | Continuar con la próxima fase |
| `1` | Fallo operativo: API, timeout, validación de artefacto, gate denegado | Leer stderr, inspeccionar artefactos y `status`, corregir y reanudar |
| `2` | Error de uso o configuración: comando inválido, flag desconocida, `factory.json` inválido | Corregir la invocación; no reintentar a ciegas |

Todo error debe incluir fase, `feature_id`, causa y próximo paso sugerido. Un error de una fase no marca `Cancelled`; marca `Failed` y habilita reanudación.

## 8. Requisitos no funcionales

| ID | Requisito | Objetivo medible | Verificación |
|---|---|---|---|
| **NFR-01** | Performance de demo | `demo --reset` < 60 s en una laptop de 4 núcleos, solución compilada | AC-10 |
| **NFR-02** | Seguridad por defecto | Sin secretos en artefactos/logs; policies deniegan por defecto; sin shell arbitrario | AC-09 + revisión manual |
| **NFR-03** | Auditabilidad | Cada fase deja artefacto, timestamp, modelo usado y resultado en SQLite | AC-06, AC-07 |
| **NFR-04** | Costo controlado | Demo y CI offline con costo $0; presupuesto por feature y fallback ante rate limit | Revisión de corrida |
| **NFR-05** | Portabilidad | Windows 11, Linux x64 y macOS con .NET 11; rutas vía APIs del runtime | AC-01, bootstrap |
| **NFR-06** | Confiabilidad | Reanudación sin pérdida de evidencia; escrituras atómicas; sin duplicados | AC-03, AC-07 |
| **NFR-07** | Determinismo offline | Dos corridas con igual entrada generan los mismos artefactos funcionales | AC-04, AC-05, AC-10 |
| **NFR-08** | Mantenibilidad | Policies Rego versionadas, criterios declarativos y comandos con help | AC-02, AC-09 |

**Performance**: `--help` < 2 s, `init` < 5 s, review offline < 10 s. El build real no tiene SLA de segundos: se mide por tarea y se limita con `--max-parallel`.

**Seguridad**: no se registran claves ni headers de autorización. Los prompts no incluyen secretos; los diffs se tratan como datos no confiables. El acceso a `secrets/`, `.env` y material criptográfico está denegado por policy.

**Costo**: cada corrida real declara modelo y presupuesto. Ante `429` o presupuesto agotado, se detiene la fase con error accionable en lugar de reintentar sin límite.

**Portabilidad**: nada de rutas absolutas ni comandos específicos de shell en los scripts de criterios. Los bootstrap son idempotentes y no instalan software en silencio.

## 9. Modelo de datos resumido

| Entidad | Campos clave | Propósito |
|---|---|---|
| `features` | `id`, `ticket`, `title`, `created_at` | Identidad estable de la feature |
| `runs` | `id`, `feature_id`, `current_phase`, `status`, `started_at`, `completed_at` | Estado de la corrida y reanudación |
| `phase_events` | `run_id`, `phase`, `status`, `started_at`, `finished_at`, `error` | Auditoría fase por fase |
| `artifacts` | `run_id`, `phase`, `path`, `sha256`, `created_at` | Evidencia y detección de cambios |
| `criteria` | `feature_id`, `criterion_id`, `type`, `script`, `timeout_seconds` | Entrada ejecutable de verify |
| `verifications` | `run_id`, `criterion_id`, `passed`, `exit_code`, `duration_ms` | Resultado por criterio |
| `findings` | `run_id`, `file`, `line`, `severity`, `category`, `adversarial_verdict` | Hallazgos unificados del review |
| `worklist` | `run_id`, `finding_id`, `assignee`, `priority` | Plan de corrección |
| `learnings` | `feature_id`, `kind`, `path`, `created_at` | Patrones y regresiones |

SQLite en `data/factory.db` es la persistencia operativa. Los artefactos Markdown/JSON son portables y revisables en PR. Los IDs de hallazgo se conservan entre review y learn para poder escribir la regresión correcta.

## 10. Riesgos y mitigaciones

| Riesgo | Impacto | Mitigación |
|---|---|---|
| Nondeterminismo de modelos | Reviews y specs difíciles de comparar | Modo offline con fixtures; hash de entrada; prompts versionados; tie-breaker explícito |
| Prompt injection en diff o ticket | Un agente sigue instrucciones maliciosas | Diff como dato, no instrucción; allowlist de herramientas; policies; revisión humana |
| Falsos positivos del review | Ruido y bloqueos innecesarios | Dedup, 3 skeptics, veredicto `Rejected`/`Deferred`, triage humano |
| Aumento de costo por reintentos | Presupuesto excedido | Límite por feature, `--offline` para desarrollo, parada ante 429 |
| Diferencias Windows/Linux | Scripts y rutas rotas | Bootstrap separado, APIs de path, CI en ambos SO |
| DB locked por proceso concurrente | Comandos fallan | Una corrida por feature, timeout de SQLite, diagnóstico claro; backup antes de tocar la DB |
| Drift entre policy y código | Gate que no refleja la regla real | `opa test` en CI, tests de policies, revisión de cambios en `policies/` |
| Expectativa de integraciones no implementadas | Demo “verde” sin PR real | Roadmap visible: GitHub/Linear/OPA embebido no están integrados en Sprint 0 |

## 11. Dependencias

- **Runtime**: .NET SDK 11 (fijado por `global.json`), C# preview, SQLite.
- **Datos**: `Microsoft.Data.Sqlite` + Dapper.
- **Modelos**: API HTTP directa a Nemotron (primario), Claude (lead skeptic/tie-breaker) y OpenAI/Codex (skeptic). Sin wrappers de CLI.
- **Policies**: OPA 1.x para `opa test`/`opa eval` en CI. El enforcement embebido es roadmap.
- **Git**: repo local y ramas `feature/<feature-id>`; la creación de PR en GitHub es roadmap.
- **CI**: GitHub Actions con `workflow_dispatch`; secretos en GitHub Secrets.
- **Producto**: Enlatado (.NET Minimal APIs, PostgreSQL, React Native/PWA, AFIP, multi-tenant) como caso de uso real, no como dependencia del motor.

## 12. Rollout

1. **Interno (Sprint 0)**: dogfooding de esta spec, demo offline y corridas locales con claves.
2. **Piloto Enlatado**: una feature acotada end-to-end, con reviewer humano y gate manual; se comparan tiempos y hallazgos contra el flujo anterior.
3. **Uso repetido**: al menos tres features con reanudación real, learn con regresión y QA notes reutilizadas; recién ahí se evalúa automatizar más el gate.

Criterio de avance: AC-01 a AC-10 en verde, demo reproducible por otra persona y gate denegando correctamente un caso sin evidencia.

## 13. Telemetría

- **Local**: eventos de fase en SQLite, duración, modelo, resultado, costo estimado si el proveedor lo informa y cantidad de hallazgos por severidad.
- **Artefactos**: `review.json` y `test-results.json` son la fuente para métricas de calidad; no se inventan métricas que no estén respaldadas.
- **Logs**: stdout/stderr con fase y `feature_id`; sin claves, tokens ni contenido sensible.
- **Roadmap**: exportación OpenTelemetry de trazas y métricas; por ahora no está integrada.

## 14. Definición de done

- [ ] AC-01 a AC-10 ejecutables y en verde en CI, con timeout declarado.
- [ ] `factory demo --reset` corre sin claves y deja todos los artefactos esperados.
- [ ] `status` permite reanudar una feature fallida sin duplicar artefactos.
- [ ] Review adversarial deduplica, clasifica severidad y genera worklist con veredicto.
- [ ] Verify captura exit code, stdout/stderr y duración; los gaps son accionables.
- [ ] Ship genera `pr.md` y `qa-notes.md`; learn genera patrón y regresión.
- [ ] `opa test policies/` pasa y el gate deniega merge sin evidencia.
- [ ] README/runbook actualizados y limitaciones de roadmap explícitas.

## 15. Trazabilidad requisito → fase → artefacto → test

| Requisito | Fase | Artefacto | Test |
|---|---|---|---|
| **R-01** Orquestación de fases y estados | spec → learn | `status` + DB `runs`/`phase_events` | AC-03, AC-10 |
| **R-02** Spec con criterios ejecutables | spec | `spec.md`, `criteria.json`, `context.json` | AC-04 |
| **R-03** Plan con tareas y trazabilidad | plan | `plan.md`, `tasks.json`, `traceability.json` | AC-05 |
| **R-04** Build paralelo y plan de build | build | `build-plan.json` + cambios | AC-01, AC-10 |
| **R-05** Review adversarial y dedup | review | `unified_findings.json`, `adversarial_verdict.json` | AC-06 |
| **R-06** Worklist y severidad accionable | review | `worklist.json`, `review.json`, `review.md` | AC-06 |
| **R-07** Verify con timeout y evidencia | verify | `test-results.json`, `gaps.json` | AC-07 |
| **R-08** Ship con PR body y QA notes | ship | `pr.md`, `qa-notes.md` | AC-08 |
| **R-09** Learn con patrón y regresión | learn | `learning.json`, `patterns/`, `regression/` | AC-08 |
| **R-10** Policies de permisos y gate | transición a ship | `policies/*.rego` | AC-09 |

La cadena se cierra así: `criteria.json` referencia cada AC; `traceability.json` vincula AC con tareas; `test-results.json` registra la ejecución; `gaps.json` explica lo que falta; el gate de merge usa esa evidencia. Si un requisito no tiene artefacto y test asociado, no está listo para ship.
