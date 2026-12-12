# Architecture — Seniority Factory

> Documento vivo. **Estado:** Sprint 0. **Última actualización:** 2026-12-12. **ADR principal:** [ADR-001](docs/adr/ADR-001-pipeline-engine.md).
> Lo marcado como *Roadmap* no existe todavía; no lo uses como dependencia operativa.

## 1. Resumen ejecutivo

Seniority Factory es un orquestador multi-agente interno que automatiza el ciclo de vida de una feature: ticket → spec → plan → build paralelo → review adversarial → verify con criterios ejecutables → ship → learn. No es un chatbot ni un wrapper de asistentes: es una fábrica de cambios verificables donde cada fase deja artefactos versionados y cada criterio de aceptación es un script.

El producto real que valida la fábrica es **Enlatado**: PWA POS + Minimal APIs .NET + AFIP + multi-tenant, PostgreSQL, Docker, Vercel/AWS. Factory es la herramienta interna; Enlatado es el primer cliente y el campo de dogfooding. Sprint 0 entrega pipeline, CLI `--offline`, review adversarial, verify y artefactos. GitHub PR, Linear, OPA en runtime, Roslyn y OpenTelemetry son roadmap.

## 2. Contexto: Factory vs. Enlatado

| Dimensión | Seniority Factory | Enlatado |
|---|---|---|
| Naturaleza | Herramienta interna de desarrollo | Producto comercial |
| Usuarios | Agentes e ingenieros | Comercios que venden y facturan |
| Stack | .NET 11, SQLite, HTTP APIs, Git | PWA + Minimal APIs .NET, PostgreSQL, Docker, Vercel/AWS |
| Dominio | Pipeline, evidencia, quality gates | Ventas, caja, stock, AFIP, multi-tenant |
| Éxito | Features con criterios ejecutables y review adversarial | Operación fiscal correcta y ventas sin fricción |

La separación es deliberada: Factory no contiene lógica de negocio de Enlatado. Opera sobre un workspace configurado, lee sus contratos y escribe `docs/factory/<feature-id>/` dentro del repo objetivo para que los artefactos viajen con el código.

## 3. Principios y reglas de oro

1. **Un agente, una responsabilidad.** Cada rol tiene contexto, permisos y salida acotados; nadie hace dos trabajos a la vez.
2. **Criterio de aceptación = script ejecutable.** Una frase sin comando asociado es intención, no criterio. `criteria.json` define "terminado".
3. **Contexto aislado por subtarea.** Cada agente recibe solo lo necesario; los reviewers no ven findings de pares ni el veredicto esperado.
4. **Adversarial por defecto.** Seis reviewers atacan el diff y tres skeptics cross-model juzgan cada finding. El consenso se exige; la unanimidad no se presume.
5. **Humano solo decide.** El humano no ejecuta tareas mecánicas: aprueba merge, waivers y políticas. La autonomía es para el trabajo; la decisión es humana.
6. **Corrección única.** Un finding confirmado se corrige en la causa raíz, una vez, y deja test de regresión, patrón y regla. No se parchea el síntoma en cada feature.
7. **Todo versionado en Git.** Spec, plan, review, evidencias, PR body, QA notes y aprendizajes viven en el repo. SQLite indexa; Git es la memoria durable.
8. **Modularidad granular.** Proyectos chicos, contratos en `Factory.Core`, dependencias en una dirección. Si un componente no se testea solo, está mal cortado.
9. **Offline-first.** `--offline` usa plantillas y fixtures deterministas: demo y CI no dependen de APIs ni claves.
10. **Dogfooding.** La primera feature de la fábrica es su propio Pipeline Engine. Si el proceso no sirve para construirse, no sirve.

| Decisión no negociable | Motivo | Consecuencia |
|---|---|---|
| Sin wrappers de CLI (`opencode run`, `codex exec`, `claude -p`) | Control de permisos, costos, formato y errores; evitar shell injection | Clientes HTTP propios (OpenAI-compatible y Anthropic) |
| Motor de pipeline propio | State machine explícita, reanudación y auditabilidad | Más mantenimiento; ver ADR-001 |
| SQLite + Git como fuente de verdad | Estado consultable + evidencia durable | La DB es índice; los artefactos son prueba |
| Cero secretos persistidos | Seguridad y reproducibilidad | Claves solo por entorno |
| Gate de merge con 0 blockers | Evita review decorativo | Fix o waiver humano explícito |

## 4. Pipeline de ocho fases

Siete fases de trabajo en orden, con estado persistido en cada transición. La octava es transversal: estado y observabilidad alimentan CLI, DB y logs.

```
 ticket + título
      │
      ▼
[1 SPEC]──▶[2 PLAN]──▶[3 BUILD]──▶[4 REVIEW]──▶[5 VERIFY]──▶[6 SHIP]──▶[7 LEARN]
    │          │           │            │             │            │           │
 spec.md     plan.md    build-plan   review.json   test-results  pr.md      learning.json
 criteria    tasks      working tree worklist      gaps.json     qa-notes   patterns/
 context     traceability + diff      verdict                   PR draft   regression/
    └──────────┴───────────┴────────────┴─────────────┴────────────┴───────────┘
                                        │
                          [8 ESTADO] runs · phases · artifacts · findings · status · OTel
 REVIEW/VERIFY ──(blockers|gaps)──▶ fixer ──▶ commits atómicos ──▶ re-verify
```

| # | Fase | Comando | Salida principal | Gate de salida |
|---|---|---|---|---|
| 1 | Spec | `factory spec <ticket> --title "<titulo>"` | `spec.md`, `criteria.json`, `context.json` | ≥1 criterio con script |
| 2 | Plan | `factory plan <feature-id>` | `plan.md`, `tasks.json`, `traceability.json` | Todo criterio mapeado a tareas |
| 3 | Build | `factory build <feature-id> [--execute]` | `build-plan.json` + cambios en working tree | Tareas completas y tests verdes |
| 4 | Review | `factory review <feature-id>` | `review-input.json`, `unified_findings.json`, `adversarial_verdict.json`, `worklist.json`, `review.json`, `review.md` | 0 blockers confirmados |
| 5 | Verify | `factory verify <feature-id>` | `test-results.json`, `gaps.json` | Todos los criterios pasan o waiver |
| 6 | Ship | `factory ship <feature-id>` | `pr.md`, `qa-notes.md` | PR listo para revisión humana |
| 7 | Learn | `factory learn <feature-id>` | `learning.json`, `patterns/*.md`, `regression/*.md` | Patrón, regresión y propuesta `AGENTS.md` |
| 8 | Estado | `factory status [feature-id]` | Vista de corrida y fases | Siempre disponible |

`build` sin `--execute` solo genera el plan. Con `--execute` lanza builders paralelos limitados por `execution.maxParallelBuilders`. `verify --dry-run` lista comandos y timeouts sin ejecutar. `--offline` está en `spec`, `plan`, `review`, `ship` y `learn`; no llama APIs.

### Superficie CLI real

```
factory --help | --version
factory init [--force]
factory spec <ticket> --title "<titulo>" [--id <feature-id>] [--offline]
factory plan <feature-id> [--offline]
factory build <feature-id> [--execute] [--max-parallel N]
factory review <feature-id> [--diff <archivo.patch>] [--offline] [--input <review-input.json>]
factory verify <feature-id> [--dry-run]
factory ship <feature-id> [--offline]
factory learn <feature-id> [--offline]
factory status [feature-id]
factory demo [--reset]
```

## 5. Review adversarial

No busca "comentarios útiles": busca falsedades, regresiones y riesgos con evidencia, y obliga a que cada finding sobreviva a un juicio independiente.

```
              diff + spec slice + ADRs + plan
                             │
   ┌────────┬────────┬───────┼───────┬────────┬────────┐
   ▼        ▼        ▼       ▼       ▼        ▼        ▼
arch    correctness security perf    reuse    tests   (6 reviewers aislados)
   └────────┴────────┴───────┬───────┴────────┴────────┘
                             ▼
              dedup (archivo + línea + categoría + título)
                             ▼
   ┌────────────────────────────────────────────────┐
   │ skeptics: nemotron · claude · codex            │
   │ confirmed / rejected / disputed · mayoría      │
   │ Claude lead + tie-break                        │
   └───────────────────┬────────────────────────────┘
                       ▼
   severidad Blocker / Concern / Nit (security, data loss, AFIP = Blocker)
                       ▼
   review.json · review.md · worklist.json
                       ▼
   fixer → commits atómicos → re-verify → gate: 0 blockers
```

1. **4.1 Reviewers paralelos.** Seis reviewers con contexto aislado reciben diff, spec slice, ADRs y plan. No ven findings de pares.
2. **4.2 Dedup/reconcile.** Se agrupa por archivo, línea y categoría, con similitud de título como desempate, y se conserva la evidencia más fuerte.
3. **4.3 Skeptics cross-model.** Nemotron, Claude y Codex/OpenAI juzgan cada finding; Codex/OpenAI aporta la mirada de implementación/correctness, el consenso es por mayoría y Claude es lead skeptic/tie-breaker: la decisión es "dale la razón a claudecode".
4. **4.4 Severidad.** `Blocker`, `Concern` o `Nit` con reglas explícitas; security crítico, pérdida de datos o comprobante AFIP inválido son `Blocker`.
5. **4.5 Reporte y worklist.** `review.json` machine-readable, `review.md` narrativa y `worklist.json` con finding, assignee y prioridad `P0`–`P3`.
6. **4.6 Fixer.** Aplica o argumenta, hace commits atómicos, re-ejecuta verify y vuelve al review. Con un blocker confirmado no hay ship.

## 6. Componentes y responsabilidades

| Proyecto | Responsabilidad | Límite |
|---|---|---|
| `Factory.Core` | Dominio (`FeatureRun`, `PhaseName`, `RunStatus`, `Finding`, `Severity`, `FindingCategory`, `Criterion`, `WorkItem`, `ReviewReport`), `IFactoryStore`, `IProcessRunner`, `IClock`, settings, paths | Sin HTTP, Git ni filesystem concreto |
| `Factory.Orchestration` | `PipelineEngine`, fase runners, `SqliteFactoryStore`, `DemoRunner` | No implementa review ni verify |
| `Factory.Agents` | `ModelRouter`, clientes HTTP OpenAI-compatible (Nemotron/OpenAI/Ollama), cliente Anthropic, `PromptLoader`, `AgentRunner` | Sin wrappers de CLI ni dominio |
| `Factory.Review` | 6 reviewers, dedup/reconcile, verificación adversarial, severidad, worklist, reporte | No sale del flujo de review |
| `Factory.Verify` | Ejecuta `criteria.json` con subprocess y timeout; produce resultados y gaps | No interpreta ni arregla fallos |
| `Factory.Ship` | PR body y QA notes | GitHub/Linear reales: roadmap |
| `Factory.Learn` | Patrones, regression blueprint y propuesta de `AGENTS.md` | Sugiere; no reescribe políticas |
| `Factory.Git` | Diff, branch, commit, push | Sin operaciones destructivas |
| `Factory.Integrations` | Contratos GitHub/Linear | Implementación: roadmap |
| `Factory.CLI` | Parser, comandos, `factory.json`, `--offline` | Sin reglas del pipeline |
| `policies/` | `agent_permissions.rego`, `review_severity.rego`, `merge_gates.rego` | OPA runtime: roadmap; hay fallback |
| `prompts/review/` | 6 prompts de reviewers + 3 de skeptics | Versionados por PR |
| `tests/` | `Factory.Core.Tests`, `Factory.Review.Tests` (xUnit), `integration` | Sin APIs reales en CI |

## 7. Dependencias permitidas

```
Factory.CLI
  ├─▶ Orchestration ─▶ Agents ─▶ Core
  ├─▶ Review ────────▶ Agents ─▶ Core
  ├─▶ Verify ─────────────────▶ Core
  ├─▶ Learn ──────────────────▶ Core
  └─▶ Ship ─▶ Git ────────────▶ Core
             └─▶ Integrations ─▶ Core
```

- `Factory.Core` no referencia ningún otro proyecto.
- Las fases dependen de `Core`; `Orchestration` y `Review` pueden depender de `Agents`.
- `Ship` depende de `Git` e `Integrations`; `Learn` y `Verify` no dependen de `Ship`.
- `CLI` es la única capa de composición; ningún proyecto referencia `CLI`.
- Sin ciclos. Un proyecto nuevo entra por contrato en `Core`.
- `Integrations` expone contratos; no filtra SDKs de GitHub o Linear.

## 8. Flujo de datos y artefactos versionados

Cada feature tiene un directorio estable, versionado en Git:

```
docs/factory/<feature-id>/
├── spec.md · criteria.json · context.json
├── plan.md · tasks.json · traceability.json · build-plan.json
├── review-input.json · unified_findings.json · adversarial_verdict.json
├── worklist.json · review.json · review.md
├── test-results.json · gaps.json · pr.md · qa-notes.md
└── learning.json · patterns/*.md · regression/*.md
```

| Artefacto | Produce | Consume | Contrato |
|---|---|---|---|
| `spec.md` / `context.json` | Spec writer | Planner, reviewers, humanos | Markdown + contexto |
| `criteria.json` | Spec writer | Verify, planner, reviewers | Criterios ejecutables |
| `plan.md` / `tasks.json` / `traceability.json` | Planner | Builders, review, verify | Tareas + criterio → tarea |
| `build-plan.json` | Build | Review, ship | Archivos, orden, paralelismo |
| `review-input.json` / `unified_findings.json` / `adversarial_verdict.json` | Build/Review | Reviewers, skeptics, fixer | Diff + findings + veredicto |
| `worklist.json` / `review.json` / `review.md` | Review | Fixer, ship, learn, `status` | Contrato + narrativa |
| `test-results.json` / `gaps.json` / `pr.md` / `qa-notes.md` | Verify/Ship | GitHub, QA humano | Evidencia y notas |
| `learning.json` / `patterns/` / `regression/` | Learn | Próximas features, `AGENTS.md` | Patrón, test, regla |

Los nombres son estables para permitir idempotencia: re-ejecutar una fase reescribe su artefacto, agrega una entrada en `phases` y no duplica la feature. Los artefactos son la evidencia; la DB es el índice.

### Contrato `criteria.json`

```json
[
  { "id": "AC-03", "description": "init es idempotente y migra SQLite sin duplicar tablas",
    "type": "integration", "script": "dotnet test tests/Factory.Core.Tests --filter \"FullyQualifiedName~InitCommandTests\"",
    "timeout_seconds": 120, "environment": {} },
  { "id": "AC-06", "description": "El review adversarial deduplica, aplica severidad y produce veredicto",
    "type": "integration", "script": "dotnet test tests/Factory.Review.Tests --filter \"FullyQualifiedName~AdversarialReviewTests\"",
    "timeout_seconds": 180, "environment": {} }
]
```

### Contrato `tasks.json`

```json
{
  "featureId": "feat-001-pipeline-engine",
  "specId": "feat-001-pipeline-engine",
  "tasks": [
    { "id": "T-001", "title": "Modelar Run, Phase y artefactos en Factory.Core",
      "type": "Implementation", "files": ["src/Factory.Core/Models/Run.cs"],
      "testFilter": "FullyQualifiedName~RunTests", "dependsOn": [], "estimatedEffort": "S",
      "context": { "adr": "docs/adr/ADR-001-pipeline-engine.md", "criterionIds": ["AC-01"] } },
    { "id": "T-002", "title": "Implementar SqliteFactoryStore y transacciones de fase",
      "type": "Implementation", "files": ["src/Factory.Orchestration/Storage/SqliteFactoryStore.cs"],
      "testFilter": "FullyQualifiedName~SqliteFactoryStoreTests", "dependsOn": ["T-001"],
      "estimatedEffort": "M", "context": { "tables": ["runs", "phases", "artifacts", "findings"] } }
  ]
}
```

### Contrato `review.json`

```json
{
  "runId": "run-20261212-001",
  "featureId": "feat-001-pipeline-engine",
  "findings": [
    { "id": "F-001", "file": "src/Factory.Orchestration/PipelineEngine.cs", "line": 142,
      "severity": "Blocker", "category": "Correctness", "title": "La reanudación puede saltear la fase Review",
      "evidence": "Si CurrentPhase queda en Build y review.json existe, el handler avanza a Verify sin ejecutar review.",
      "suggestedFix": "Derivar la fase siguiente del estado persistido y validar los artefactos previos.",
      "patternRef": "patterns/resume-from-persisted-state.md", "adversarialVerdict": "Confirmed" }
  ],
  "summary": { "blockers": 1, "concerns": 0, "nits": 0, "total": 1 },
  "worklist": [{ "findingId": "F-001", "assignee": "fixer", "priority": "P0" }],
  "adversarialConsensus": "3/3 skeptics confirmaron F-001; Claude lideró el consenso.",
  "reviewers": ["architecture", "correctness", "security", "performance", "reuse", "tests"],
  "skeptics": ["nemotron", "claude", "codex"],
  "duration": "00:04:12", "completedAt": "2026-12-12T15:42:10Z"
}
```

## 9. Persistencia SQLite

`data/factory.db` guarda el estado operativo; los artefactos completos viven en Git.

| Tabla | Campos clave | Rol |
|---|---|---|
| `runs` | `id`, `feature_id`, `current_phase`, `status`, `started_at`, `completed_at`, `metadata_json` | Corrida y fase actual |
| `phases` | `run_id`, `phase`, `status`, `attempt`, `started_at`, `completed_at`, `output_path`, `error` | Intentos y auditoría por fase |
| `artifacts` | `run_id`, `phase`, `kind`, `path`, `sha256`, `created_at` | Índice de evidencia versionada |
| `findings` | `id`, `run_id`, `file`, `line`, `category`, `severity`, `verdict`, `title`, `evidence`, `pattern_ref` | Hallazgos y reincidencias |

Por qué no JSON sueltos:

- **Consulta:** `factory status` responde fase, estado, fallos y blockers sin parsear veinte archivos.
- **Concurrencia:** SQLite serializa escrituras y evita dos procesos avanzando la misma feature.
- **Reanudación:** la transición y su artefacto se confirman juntos; si el proceso muere, no queda a medias.
- **Auditoría:** `phases` conserva intentos, errores y duración; `findings` permite ver reincidencias.
- **Índice, no fuente de verdad:** sin DB, los artefactos de Git siguen siendo evidencia; la DB se reconstruye.

Sprint 0 usa WAL, una conexión por operación y transacciones cortas. El store crea el esquema al inicializar, sin servidor externo.

## 10. Model router y ejecución de agentes

| Rol | Modelo primario | Proveedor | Fallback |
|---|---|---|---|
| Spec writer / Planner | Nemotron | NVIDIA NIM, OpenAI-compatible | Plantilla offline |
| Reviewers (6) | Nemotron | NVIDIA NIM, OpenAI-compatible | Fixtures offline |
| Skeptic 1 | Nemotron | NVIDIA NIM, OpenAI-compatible | Veredicto fixture |
| Skeptic 2 / lead / tie-break | Claude | Anthropic API directa | Veredicto fixture |
| Skeptic 3 | Codex / OpenAI | OpenAI-compatible | Veredicto fixture |
| Builder | Modelo configurado | OpenAI-compatible / Anthropic | No ejecuta offline |
| Learner | Modelo configurado | OpenAI-compatible | Plantilla offline |

`factory.json` define `models`, `agents`, `review.leadSkeptic` y `execution.maxParallelBuilders`. El router resuelve modelo, cliente, timeout y reintentos por rol; ningún agente elige proveedor en runtime.

**Contexto aislado.** `AgentRunner` arma un sobre por subtarea. Un reviewer recibe diff, spec slice, ADRs y plan, nunca findings de pares. Un skeptic recibe finding, evidencia y slice, sin identidad del reviewer. Un builder recibe su tarea, archivos y filtro de tests, no el plan de otros.

**Prompts versionados.** `PromptLoader` carga desde `prompts/` y registra el hash en la corrida. Un cambio de prompt va por PR con diff y justificación. Los de review viven en `prompts/review/`.

**Fallos y costos.** Los clientes reintentan 429/5xx con backoff exponencial y jitter, con límite y timeout. Un fallo definitivo marca la fase `Failed` y persiste el error; no se convierte en artefacto vacío. Cada llamada registra modelo, tokens y duración. Sprint 0 mide costo; el corte automático por presupuesto es roadmap. El fan-out se limita para evitar picos y rate limits.

## 11. Policies y quality gates

`policies/` expresa la intención en OPA/Rego y se puede validar con `opa test`/`opa eval`. La evaluación embebida (`OpaDotNet.Wasm`) es roadmap; Sprint 0 aplica el fallback built-in equivalente en C#.

| Política | Decide | Fallback Sprint 0 |
|---|---|---|
| `agent_permissions.rego` | Lee, escribe y ejecuta cada agente | Allowlist en `AgentRunner` y runners |
| `review_severity.rego` | `Blocker` / `Concern` / `Nit` | Reglas en `Factory.Review` |
| `merge_gates.rego` | Ship y merge | Chequeos en pipeline y CLI |

| Agente | Lee | Escribe | Ejecuta |
|---|---|---|---|
| Spec writer | Ticket, contexto, ADRs | `spec.md`, `criteria.json`, `context.json` | Nada |
| Planner | Spec, criterios, contexto | `plan.md`, `tasks.json`, `traceability.json` | Nada |
| Builder | Tarea, archivos, tests | Archivos de la tarea en el working tree | Tests/build allowlisted |
| Reviewer | Diff, spec slice, ADRs, plan | Artefactos de review | Nada |
| Skeptic | Finding y evidencia | Veredicto adversarial | Nada |
| Fixer | Worklist, findings, diff | Fix + regresión, commits atómicos | Tests allowlisted |
| Verifier | `criteria.json` | `test-results.json`, `gaps.json` | Scripts de criterios con timeout |
| Shipper | Review, verify, QA | `pr.md`, `qa-notes.md` | `git` no destructivo |
| Learner | Findings, fixes, review | `learning.json`, `patterns/`, `regression/` | Nada |

**Merge gates:** 0 blockers confirmados; criterios verdes o waiver humano registrado; review y verify completos; QA notes; sin secretos en el diff; trazabilidad criterio → tarea. El humano aprueba merge y waivers; el agente no se auto-habilita.

## 12. Seguridad

- **Secretos por entorno.** `NVIDIA_API_KEY`, `ANTHROPIC_API_KEY` y `OPENAI_API_KEY` se leen del proceso y nunca se persisten en DB, artefactos, logs ni commits. Si faltan fuera de offline, la fase falla con error claro.
- **Sin shell injection.** `IProcessRunner` recibe ejecutable y `ArgumentList`; no concatena strings en un shell. Los criterios corren como procesos, no con `cmd /c` ni `bash -c`.
- **Allowlist.** Verify y builders solo ejecutan comandos declarados y validados (`dotnet test`, `dotnet build`, `git diff`). Un comando arbitrario del ticket no se ejecuta.
- **Sandbox de builders.** Cada builder trabaja sobre el branch de la feature y solo escribe archivos asignados; sin producción, sin credenciales AFIP y sin red salvo la API del modelo. El aislamiento por worktree y el runner contenerizado son roadmap. Todo path se canonicaliza contra la raíz y se rechazan `..` y absolutos no permitidos.
- **Prompt injection.** Ticket, spec y diff son datos no confiables: se delimitan, se citan como evidencia y no pueden cambiar permisos ni instrucciones de sistema.
- **Auditoría.** Cada transición, artefacto y commit queda en `phases`, `artifacts` y Git, con `runId`, `featureId`, fase y agente, sin secretos.

## 13. Verify: criterios ejecutables

Verify no "lee" la spec: ejecuta `criteria.json`. Cada criterio declara `id`, `description`, `script`, `type` (`unit`, `integration`, `performance`, `security`, `contract`, `e2e`), `timeout_seconds` y `environment`. El ejecutor lanza un subprocess por criterio, captura stdout, stderr, exit code y duración, y escribe `test-results.json`; un fallo, timeout o script ausente produce un gap. Un criterio sin script no es válido, timeout es fallo (no skip), no hay reintentos silenciosos y `--dry-run` muestra comandos y timeouts sin ejecutar. Verify es determinista y no llama modelos.

## 14. Ship, Learn y corrección única

**Ship.** `factory ship` toma review y verify aprobados, genera `pr.md` con resumen, alcance, evidencia, riesgos y rollback, y `qa-notes.md` con escenarios, limitaciones, rollback y entorno. `Factory.Git` prepara branch y commits. La creación real de PR en GitHub y el sync con Linear son roadmap: hoy los contratos viven en `Factory.Integrations` y el artefacto queda listo para revisión humana.

**Learn.** Corre una vez por feature cerrada, no en cada iteración. Toma findings confirmados y fixes y ejecuta un ciclo único: finding confirmado → fix en la causa raíz → test que falla sin el fix → patrón en `patterns/<slug>.md` → regla en `AGENTS.md` → la próxima feature arranca con la regla.

`learning.json` registra patrones, regression blueprint y actualizaciones sugeridas de `AGENTS.md` (`Add`, `Modify`, `Remove`). La aplicación automática a `AGENTS.md` es roadmap; Sprint 0 produce la propuesta revisable. La corrección única evita el "parche por feature": cada defecto deja una defensa permanente.

## 15. Integración con Enlatado

| Fuente | Uso en Factory |
|---|---|
| Specs y ADRs | Contexto de spec, plan y review; restricciones de arquitectura |
| OpenAPI | Criterios `Contract` y revisión de compatibilidad |
| Reglas AFIP | Checks de security/correctness; comprobante inválido = blocker |
| Multi-tenant | Criterios de aislamiento y tests de integración |
| Repo GitHub | Workspace, diff, branch y PR (PR real: roadmap) |
| Ticket Linear | Entrada de `spec`; sync de estado: roadmap |
| `AGENTS.md` / `learning_state` | Reglas acumuladas que el router inyecta como contexto |

Factory no reemplaza el juicio de Enlatado: lo hace explícito y verificable. Un cambio que toca AFIP o multi-tenant no pasa con un blocker de security abierto, y los criterios cubren el caso fiscal, no solo el happy path. Los artefactos se escriben en `docs/factory/<feature-id>/` del repo objetivo para que el equipo los revise en el mismo PR.

## 16. Observabilidad, operación y recuperación

Sprint 0 usa logs locales estructurados (consola y archivo) con `runId`, `featureId`, fase, agente, duración y resultado. `factory status` lee SQLite y muestra fase, estado, blockers y artefactos. OpenTelemetry es el target —trazas por fase, duración, tokens/costo, findings y rework—; exporter y dashboards son roadmap.

Recuperación: cada handler es idempotente (artefacto y hash permiten saltar o regenerar); la transición se escribe en transacción; un `Running` stale se detecta y se reanuda desde la última fase completa; re-ejecutar el comando es la vía de recuperación, sin editar la DB; un lock por `feature_id` evita pipelines concurrentes. Backup: `data/factory.db` + `docs/factory/` en Git. La DB se reconstruye; los artefactos son evidencia primaria.

## 17. Estado de implementación — Sprint 0

| Capacidad | Estado | Nota |
|---|---|---|
| Solución .NET 11 (SDK 11.0.101, `Factory.sln`) y dominio/abstracciones en `Factory.Core` | Implementado | `net11.0`, nullable, warnings as errors |
| `PipelineEngine`, fase runners, reanudación y `SqliteFactoryStore` | Implementado | State machine; `data/factory.db` con `runs`, `phases`, `artifacts`, `findings` |
| CLI, comandos, `status`, `demo` y modo `--offline` | Implementado | Plantillas y fixtures deterministas |
| `ModelRouter`, clientes HTTP directos y `PromptLoader` | Implementado | Sin wrappers; 6 reviewers + 3 skeptics |
| Review: dedup, skeptics, severidad, worklist | Implementado | Tie-break de Claude |
| Fixer de review | Parcial | Aplica/argumenta y re-verify; automatización total roadmap |
| Verify con timeout y gaps | Implementado | Evidencia versionada |
| Ship: PR body y QA notes | Implementado | Publicación externa roadmap |
| Learn: patrones, regresión, propuesta `AGENTS.md` | Implementado | Aplicación automática roadmap |
| `Factory.Git` | Implementado | Sin operaciones destructivas |
| Contratos GitHub/Linear | Parcial | Contratos; clientes reales roadmap |
| Creación de PR en GitHub y Linear sync | Roadmap | Requieren App/token y mapeo de estados |
| OPA/Rego en runtime | Roadmap | Policies + fallback built-in |
| Analizadores Roslyn | Roadmap | Correctness estática complementaria |
| OpenTelemetry y dashboard | Roadmap | Logs locales y `status` por CLI |
| Runner contenerizado | Roadmap | Sandbox por worktree |

## 18. Roadmap por sprint

- **Sprint 0 (actual):** dominio, pipeline, SQLite, CLI offline, review adversarial, verify, ship/learn y dogfooding.
- **Sprint 1:** OPA embebida, merge gates end-to-end, GitHub App/PR, fixer endurecido y presupuesto de costo.
- **Sprint 2:** Linear sync, `learning_state` compartido, criterios AFIP/multi-tenant y piloto con Enlatado.
- **Sprint 3:** OpenTelemetry, métricas de rework/costo, dashboard, alertas, Roslyn y múltiples workspaces/features.

## 19. ADRs, trade-offs y riesgos

| ADR | Decisión | Estado |
|---|---|---|
| [ADR-001](docs/adr/ADR-001-pipeline-engine.md) | Motor propio, state machine, SQLite+Git, HTTP directo, offline-first | Aceptada |
| ADR-002, ADR-003, ADR-004 (pendientes) | Persistencia, model router y review adversarial | Propuestas |

- **Control vs. mantenimiento:** motor propio da reanudación y auditoría, pero hay que mantenerlo; interfaces chicas y tests.
- **SQLite vs. servidor:** simple y local, un solo escritor; si crece la concurrencia, se evalúa PostgreSQL.
- **Fan-out vs. costo:** 6 reviewers + 3 skeptics mejoran cobertura y multiplican tokens; contexto acotado y medición.
- **HTTP directo vs. portabilidad:** menos dependencia de CLI; el router aísla el cambio de proveedor.
- **Git + DB:** duplicación intencional para auditoría y recuperación.

| Riesgo | Impacto | Mitigación |
|---|---|---|
| Costo por fan-out | Alto | Contexto acotado, límite de paralelismo, métricas; presupuesto en Sprint 1 |
| Consenso falso de skeptics | Alto | Evidencia obligatoria, tie-break de Claude, revisión humana de blockers |
| Deriva de prompts | Medio | Hash por corrida, PR y fixtures de regresión |
| Contención de SQLite | Medio | WAL, transacciones cortas, lock por feature |
| Filtración de secretos | Alto | Env only, redacción de logs, security review |
| Dependencia de APIs | Medio | `--offline` determinista y fallback por plantilla |
| Scope creep o review sesgado | Medio | Contratos acotados, policies genéricas y dogfooding |

## 20. Dogfooding: feature 001 Pipeline Engine

La primera feature es la fábrica misma: `feat-001-pipeline-engine`, especificada en `specs/001-pipeline-engine.md`. Se ejecuta con el mismo contrato que cualquier feature y deja artefactos en `docs/factory/feat-001-pipeline-engine/`.

```
factory init
factory spec FACTORY-001 --title "Pipeline Engine" --id feat-001-pipeline-engine
factory plan feat-001-pipeline-engine
factory build feat-001-pipeline-engine --execute --max-parallel 3
factory review feat-001-pipeline-engine
factory verify feat-001-pipeline-engine
factory ship feat-001-pipeline-engine --offline
factory learn feat-001-pipeline-engine --offline
factory status feat-001-pipeline-engine
```

Qué valida: que la spec produzca criterios ejecutables para el propio motor; que el plan trace criterios a tareas y archivos reales; que el review encuentre defectos en el código que ejecuta el review; que verify sea reproducible sin APIs; que `factory demo --reset` reconstruya la demo; y que Learn deje patrones y regresiones que mejoren la próxima feature. Si una fase no puede ejecutarse sobre el propio repo, es un bug de producto.
