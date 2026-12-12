# PROGRESO — Seniority Factory

> Tablero del orquestador. Se actualiza cada vez que el usuario pide estado.
> Última actualización: **2026-12-12 10:53**

✅ terminado · 🔄 en curso · ⏳ pendiente · ⚠️ terminado con algo para revisar · ❌ falló

| # | Módulo / entregable | Estado | Quién | Nota |
|---|---|---|---|---|
| 1 | 📄 Docs (ARCHITECTURE, ADR, spec, RUNBOOK) | ✅ | — | |
| 2 | 🛡️ Políticas OPA (3 .rego) | ✅ | — | deny-by-default (AC-09) |
| 3 | 🧠 Prompts review (6 + 3 skeptics) | ✅ | — | |
| 4 | 🧠 Prompts spec/plan/build/verify/ship/learn | ✅ | Codex + Nemotron | 6/6; learn con misma estructura que ship |
| 5 | 🧱 Factory.Core | ✅ | — | |
| 6 | 🧱 Build + tests | 🔄 | 4× Nemotron #high | build ✅ 0 errores; tests 27/29 (fallan Spec y Learn offline) |
| 7 | 🧱 CLI: 11 comandos + init | ⚠️ | Nemotron | 12 comandos escritos; falta que pasen los tests |
| 8 | 🧱 Agents (`IAgent`) | ⚠️ | Nemotron | Offline + ModelRouter + Factory escritos |
| 9 | 🧱 Orchestration: Spec + Plan | ⚠️ | Nemotron | tests escritos, no compilan aún |
| 10 | 🧱 Review adversarial | ✅ | — | AC-06, con tests |
| 11 | 🧱 Verify runner | ✅ | Nemotron | 4/4 tests verdes (AC-07) |
| 12 | 🧱 Ship + Learn offline | 🔄 | Nemotron #high | Ship ✅, Learn 1 test rojo |
| 13 | 🧱 Git + Integrations | ✅ | — | |
| 14 | 🎬 `factory demo --offline` | ⚠️ | Nemotron | escrito, sin correr |
| 15 | 🧪 Tests de integración | ⏳ | — | carpeta vacía |
| 16 | 🚀 bootstrap.sh / .ps1 | ⚠️ | Nemotron #high | sintaxis OK, 1 fix; falta correrlo de punta a punta |
| 17 | 🚀 CI GitHub Actions | ⚠️ | Nemotron #high | YAML y versiones OK; falta correr en GitHub |
| 18 | 🚀 Dockerfile + compose | ⚠️ | Nemotron #high | revisado, 1 fix; falta `docker build` |
| 19 | 📘 README | ⚠️ | Codex | actualizado, revisar |

**Agentes:** Nemotron 2ª tanda (1ª cortada por timeout; log `ac-impl-nemotron2.out`) · Codex ❌ sin cuota hasta 11/01/2027.

```
Progreso  [████████████████░░░░]  16/19  84%
```

## Historial
- 2026-12-12 · Codex: bootstrap, CI, Docker, README y 5 prompts escritos; cortado por límite de uso del plan (vuelve 11/01/2027).
- 2026-12-12 · Nemotron 1ª tanda: timeout (124), escribió comandos/agents/demo; tests no compilan (13 errores). Relanzado.
- 2026-12-12 10:24 · Codex lanzado con gpt-5.6-terra/ultra: infra + prompts de fases.
- 2026-12-12 · Build arreglado, `--help` OK · auditoría AC → `AUDIT-AC.md` · primer push (c28c03c).
