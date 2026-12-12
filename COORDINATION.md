# COORDINACIÓN ENTRE AGENTES — Seniority Factory

> **Propósito:** Evitar colisiones entre Nemotron y DeepSeek trabajando en paralelo sobre el mismo repositorio.
> **Estado:** Activo desde 2026-12-12. **Actualizar** cuando cambie la asignación de tareas.

---

## 1. ASIGNACIÓN DE OWNERSHIP POR FASE/COMPONENTE

| Área / Componente | Owner Principal | Owner Secundario (review/backup) | Artefactos que ESCRIBE |
|---|---|---|---|
| **Pipeline Engine / Orchestration** | **Nemotron** | DeepSeek | `src/Factory.Orchestration/*`, `PipelineEngine.cs`, `PhaseRunners/*`, `SqliteFactoryStore.cs` |
| **Review Adversarial (6 reviewers + 3 skeptics)** | **Nemotron** | DeepSeek | `src/Factory.Review/*`, `AdversarialReviewEngine.cs`, prompts en `prompts/review/*` |
| **Verify (criteria execution, gaps)** | **DeepSeek** | Nemotron | `src/Factory.Verify/*`, `VerifyPhaseRunner.cs` |
| **Ship (PR body, QA notes, Git ops)** | **DeepSeek** | Nemotron | `src/Factory.Ship/*`, `ShipPhaseRunner.cs`, `src/Factory.Git/*` |
| **Learn (patterns, regression, AGENTS.md proposals)** | **DeepSeek** | Nemotron | `src/Factory.Learn/*`, `LearnPhaseRunner.cs` |
| **Core Domain / Abstractions / Models** | **Compartido (ver §2)** | — | `src/Factory.Core/Models/*`, `src/Factory.Core/Abstractions/*` |
| **CLI / Commands / factory.json** | **Nemotron** | DeepSeek | `src/Factory.CLI/*` |
| **Agents / ModelRouter / PromptLoader** | **Nemotron** | DeepSeek | `src/Factory.Agents/*`, `ModelRouter.cs`, `AgentRunner.cs` |
| **Integrations (GitHub/Linear contracts)** | **DeepSeek** | Nemotron | `src/Factory.Integrations/*` |
| **Tests** | **Owner del componente** | Cross-review | `tests/Factory.*.Tests/*` |
| **Docs / Architecture / Runbook / Specs** | **Compartido (ver §2)** | — | `ARCHITECTURE.md`, `RUNBOOK.md`, `specs/*`, `docs/*` |

> **Regla de oro:** *Un agente, una responsabilidad principal.* El owner principal decide diseño, API y merging. El secundario revisa PRs y puede sugerir, no reescribe sin acordar.

---

## 2. ZONAS COMPARTIDAS — PROTOCOLO DE EDICIÓN

Los siguientes archivos/proyectos son **zona compartida**. Antes de editar:

1. **Anunciá en `COORDINATION.log`** (ver §3) qué vas a tocar y por qué.
2. **Esperá ACK** del otro agente (máx. 15 min en horario laboral, sino asumí ok).
3. **Hacé commit atómico** con mensaje claro: `coord: <área> - <cambio breve>`.
4. **Corré tests afectados** antes de avisar "listo".

### Archivos compartidos críticos
| Archivo | Quién toca qué |
|---|---|
| `src/Factory.Core/Models/*.cs` | Nemotron: `Run.cs`, `Phase.cs`, `Finding.cs`, `Review*.cs` · DeepSeek: `Verify.cs`, `Ship.cs`, `Learn.cs`, `Plan.cs`, `Spec.cs` |
| `src/Factory.Core/Abstractions/*.cs` | Nemotron: `IStateStore`, `IPolicyEngine` · DeepSeek: `IProcessRunner`, `IClock` |
| `ARCHITECTURE.md` | Sección 1-12: Nemotron · Sección 13-20: DeepSeek · Tablas transversales: acordar |
| `RUNBOOK.md` | Nemotron: §1-6 (pipeline, review, verify) · DeepSeek: §7-12 (ship, learn, operación, CI) |
| `factory.json` / `global.json` / `Directory.Build.props` | Anunciar siempre; commits separados por agente |
| `specs/001-pipeline-engine.md` | Nemotron (es dueño de la spec dogfooding) |

---

## 3. LOG DE COORDINACIÓN — `COORDINATION.log`

**Ubicación:** `C:\Users\tomas\Desktop\Portfolio\factory\seniority-factory\COORDINATION.log`

**Formato (append-only, una línea por entrada):**
```
[YYYY-MM-DD HH:MM] <AGENTE> <ACCIÓN> <ARCHIVOS> <NOTAS>
```

**Acciones válidas:**
- `START` — Empiezo a trabajar en esto (reserva suave)
- `EDIT` — Voy a editar (requiere ACK si es zona compartida)
- `COMMIT` — Commit listo, tests pasan
- `BLOCKED` — Necesito algo del otro agente
- `DONE` — Terminé la tarea asignada
- `SYNC` — Punto de sincronización voluntario

**Ejemplo:**
```
[2026-12-12 14:32] NEMOTRON START src/Factory.Orchestration/PipelineEngine.cs Refactor state machine
[2026-12-12 14:33] DEEPSEEK ACK PipelineEngine.cs OK, no toco Orchestration hoy
[2026-12-12 15:10] NEMOTRON COMMIT src/Factory.Orchestration/PipelineEngine.cs Tests verdes
[2026-12-12 15:12] DEEPSEEK START src/Factory.Verify/VerifyPhaseRunner.cs Implement timeout handling
```

> **Regla:** Si no hay `ACK` en 15 min (horario laboral) o 2 hs (fuera de horario), asumí ok y procedé. Si el otro agente aparece y hay conflicto, **el que hizo `START` primero tiene prioridad**; el otro rebasa a tarea secundaria o espera.

---

## 4. SEPARACIÓN DE TAREAS GRANDES (WORKSTREAMS)

Basado en el **Sprint 0** del `ARCHITECTURE.md` y la spec `001-pipeline-engine.md`:

### WORKSTREAM A — Nemotron (Pipeline Core + Review)
| Tarea | Archivos objetivo | Criterios de aceptación (AC) |
|---|---|---|
| **A1** PipelineEngine state machine + reanudación | `PipelineEngine.cs`, `SqliteFactoryStore.cs`, `PhaseRunners/*` | AC-01, AC-03, AC-10 |
| **A2** Spec + Plan phase runners (offline-first) | `SpecPhaseRunner.cs`, `PlanPhaseRunner.cs`, prompts | AC-04, AC-05 |
| **A3** Review adversarial: 6 reviewers + dedup + skeptics | `AdversarialReviewEngine.cs`, `prompts/review/*` | AC-06 |
| **A4** ModelRouter + AgentRunner + PromptLoader | `src/Factory.Agents/*` | AC-02, AC-10 |
| **A5** CLI commands + factory.json | `src/Factory.CLI/*` | AC-02 |

### WORKSTREAM B — DeepSeek (Verify + Ship + Learn + Integrations)
| Tarea | Archivos objetivo | Criterios de aceptación (AC) |
|---|---|---|
| **B1** VerifyPhaseRunner: ejecución criteria.json con timeout | `VerifyPhaseRunner.cs`, `criteria.json` schema | AC-07 |
| **B2** ShipPhaseRunner: PR body + QA notes + Git ops | `ShipPhaseRunner.cs`, `src/Factory.Git/*` | AC-08 |
| **B3** LearnPhaseRunner: patterns + regression + AGENTS.md | `LearnPhaseRunner.cs` | AC-08 |
| **B4** Integrations contracts (GitHub/Linear) | `src/Factory.Integrations/*` | Roadmap (preparar contratos) |
| **B5** Tests de Verify/Ship/Learn + CI pipeline | `tests/Factory.Verify.Tests/*`, `tests/Factory.Core.Tests/*` | AC-07, AC-08, AC-09 |

> **Dependencias cruzadas mínimas:**
> - Nemotron entrega `build-plan.json` y `review-input.json` → DeepSeek consume en Verify/Ship
> - DeepSeek entrega `test-results.json` + `gaps.json` → Nemotron usa en Learn (patrones)
> - **Punto de sincronización obligatorio:** cuando ambos hayan completado A1/A2/A3 y B1 → `factory demo --reset` debe pasar (AC-10)

---

## 5. CONFLICTOS Y RESOLUCIÓN

| Situación | Resolución |
|---|---|
| **Mismo archivo, ambos quieren editar** | Gana quien hizo `START` primero en `COORDINATION.log`. El otro espera o toma tarea paralela. |
| **Cambio en zona compartida rompe tests del otro** | Quien rompe revierte o fixea en el mismo commit. Comunicar en log: `BROKE <test> - fixing`. |
| **Divergencia de diseño en abstracción compartida** | 1) Sync meeting 15 min (o async por log con propuestas). 2) Si no hay consenso en 1h → **Nemotron decide en Core/Orchestration/Review**, **DeepSeek decide en Verify/Ship/Learn/Integrations**. 3) Documentar decisión en `ARCHITECTURE.md` o `ADR`. |
| **Merge conflict en Git** | Rebase local, resolver, testear, commit `coord: merge fix <área>`. No force-push a main. |
| **Uno avanza mucho y el otro está bloqueado** | El bloqueado escribe `BLOCKED` en log con qué necesita. El otro prioriza desbloquear (exportar interfaz, generar fixture, mockear). |

---

## 6. COMUNICACIÓN ASÍNCRONA (SIN REUNIONES)

1. **`COORDINATION.log`** = fuente de verdad operativa. Leer al inicio de cada sesión.
2. **Commits atómicos + mensajes claros** = documentación implícita.
3. **PRs internos** (branch `coord/<agent>/<tarea>`) para cambios > 200 líneas o diseño nuevo. El otro agente revisa en < 4h laborales.
4. **`SYNC` diario** (opcional): una línea en log al final del día: `[DATE] NEMOTRON SYNC Done A1,A2. Blocked en A3 por fixture skeptics. Next: A3.`

---

## 7. CHECKLIST DE INICIO DE SESIÓN (CADA AGENTE)

Al empezar a trabajar:
1. `git pull --rebase`
2. `cat COORDINATION.log` (últimas 50 líneas)
3. `factory status` (ver features activas)
4. `dotnet build Factory.sln -c Release` (verificar baseline)
5. Anunciar `START` en log con lo que vas a tocar hoy
6. Verificar que no hay `BLOCKED` tuyo pendiente sin resolver

---

## 8. DEFINICIÓN DE "TERMINADO" PARA TAREAS COMPARTIDAS

Una tarea compartida (ej. `Factory.Core.Models.Run.cs`) está **Done** cuando:
- [ ] Owner principal hizo `COMMIT` con tests verdes
- [ ] Owner secundario hizo `ACK` en log (revisó diff, tests pasan)
- [ ] No hay `BLOCKED` abierto relacionado
- [ ] `factory demo --reset` sigue pasando (AC-10)

---

## 9. ESCALAMIENTO

Si hay desacuerdo técnico que no se resuelve en 2h async:
1. Escribir `ESCALATION` en log con opciones A/B/C y trade-offs
2. Esperar respuesta del otro agente (máx 4h laborales)
3. Si no hay respuesta → **Owner principal del área decide** (ver §1) y documenta en `ADR-XXX.md`
4. El otro agente puede reabrir con `REVISIT` si aparece evidencia nueva

---

## 10. ARTEFACTOS DE COORDINACIÓN (NO TOCAR SIN ACORDAR)

| Archivo | Propósito | Owner |
|---|---|---|
| `COORDINATION.md` | Este archivo | Ambos (editar solo con ACK mutuo) |
| `COORDINATION.log` | Log operativo append-only | Ambos (append only) |
| `factory.json` | Config runtime | Nemotron (anunciar cambios) |
| `data/factory.db` | SQLite runtime | **Nadie edita a mano** (solo vía CLI) |
| `docs/factory/*` | Artefactos por feature | Pipeline (automático) |

---

> **Recordatorio:** El objetivo es **velocidad sin colisiones**. Si una regla de este archivo frena más de lo que ayuda, proponer cambio en log con `PROPOSE_COORD_CHANGE` y acordar en 30 min. La coordinación sirve al código, no al revés.

---

**Firmado / ACK inicial:**
- [ ] Nemotron: `START COORDINATION.md` — leer y confirmar en log
- [ ] DeepSeek: `START COORDINATION.md` — leer y confirmar en log