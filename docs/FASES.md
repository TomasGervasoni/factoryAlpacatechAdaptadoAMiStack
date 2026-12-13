# Fases de la factory — lectura rápida

```
ticket → 1 SPEC → 2 PLAN → 3 BUILD → 4 REVIEW → 5 VERIFY → 6 SHIP → 7 LEARN → software listo
                              ↑            │           │
                              └── FIXER ◄──┴───────────┘   (si hay blockers o gaps)
         [8 ESTADO] corre todo el tiempo: te muestra dónde va y te pregunta
```

## Fases en orden (el ticket pasa por cada una)

| # | Fase | De qué se encarga | Cómo la controlás |
|---|---|---|---|
| 1 | **Spec** | Pasa el ticket a spec + criterios de aceptación con script | `factory spec <ticket> --title "..."` · revisá `spec.md` y `criteria.json` |
| 2 | **Plan** | Divide en tareas y mapea cada criterio a una tarea | `factory plan <id>` · revisá `tasks.json` |
| 3 | **Build** | Agentes escriben el código en paralelo | `factory build <id>` (solo plan) · `--execute` (escribe) |
| 4 | **Review** | 6 reviewers atacan el diff, 3 skeptics confirman | `factory review <id>` · mirá `review.md`: 0 blockers |
| 5 | **Verify** | Corre los scripts de cada criterio | `factory verify <id>` · `--dry-run` para ver sin ejecutar · `gaps.json` |
| 6 | **Ship** | Arma el PR y las notas de QA | `factory ship <id>` · leé `pr.md` y `qa-notes.md`, vos aprobás |
| 7 | **Learn** | Guarda patrones y regresiones para próximos tickets | `factory learn <id>` · `patterns/`, `regression/` |

**Fixer (vuelta atrás):** si Review o Verify encuentran algo, corrige, commitea y re-verifica. No es una fase aparte; lo ves en `worklist.json`.

## Fase que corre todo el tiempo

| # | Fase | De qué se encarga | Cómo la controlás |
|---|---|---|---|
| 8 | **Estado** | Guarda cada corrida, fase y hallazgo; te da feedback | `factory status [<id>]` |

**Feedback de Estado (regla):** en cada reporte el orquestador da un **recap corto con íconos** (un párrafo: qué terminó ✅, qué corre 🔄, qué falta ⏳, problemas ❌/🪫) y, si hay una decisión tuya pendiente, te la pregunta en una línea simple al final. Tabla completa solo a pedido.

Todas tienen `--offline` (spec, plan, review, ship, learn) para probar sin llamar APIs.

## Quién hace cada fase (al construir con agentes, sin gastar tokens de Claude)

| Fase | Agente | Esfuerzo | Si se traba |
|---|---|---|---|
| 1 Spec · 2 Plan | Nemotron | alto (`#high`) | Gemini |
| 3 Build | Nemotron | alto | partir en tareas chicas; luego Gemini |
| 4 Review | Nemotron + Gemini (skeptic) | alto | — |
| 5 Verify | Nemotron verificador | alto (necesita buen resultado) | relanzar con tarea más chica |
| 6 Ship · 7 Learn | Nemotron | normal | — |
| ↺ Fixer | Nemotron | alto | Gemini |
| Dudas con errores en ciclo | Gemini CLI | — | recién ahí al usuario |
| 8 Estado | Claude (solo lee veredictos y arma el tablero) | — | — |

> ⛔ **Codex no se usa** (suspendido hasta nuevo aviso, 2026-12-13). Su lugar lo ocupa Gemini CLI.
