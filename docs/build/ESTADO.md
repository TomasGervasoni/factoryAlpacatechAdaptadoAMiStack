# ESTADO — Orquestación de Seniority Factory

> Archivo de estado del orquestador (Claude Code). **Después de un /clear, leer esto primero.**
> Última actualización: 2026-12-12. Sin claves ni tokens en este archivo.

## Rol

- **Claude Code = orquestador.** No escribe código: reparte tareas a nemotron y gemini (Codex suspendido), revisa resultados (tail corto, sin leer archivos enteros) y verifica con build/tests.
- **Trabajo pesado → Nemotron 3 Ultra** (opencode). Gemini CLI como alternativa (Codex suspendido hasta nuevo aviso).
- **deepseek** (opencode, chat del usuario) también escribe en el repo. Coordina con `COORDINATION.md` / `COORDINATION.log` (los reescribió deepseek; asumen Nemotron + DeepSeek con workstreams A/B).
- Si un agente tira **429 / quota / key inválida** → avisar al usuario "se acabó <agente>, rotá la clave" y **no reintentar en bucle**.

## Cómo lanzar agentes

Desde `seniority-factory/`, en Bash, en background, salida a `.out`:

```bash
# Nemotron 3 Ultra (opencode)
timeout 600 opencode run -m nvidia/nvidia/nemotron-3-ultra-550b-a55b "<prompt>" > docs/build/<tarea>.out 2>&1

# Gemini CLI (carpeta confiada; sin --yolo): timeout 1800 gemini --approval-mode auto_edit -p "<prompt>" > logs/agents/<tarea>.out 2>&1
# [SUSPENDIDO] Codex (CLI en C:/Users/tomas/AppData/Roaming/npm/codex) — todavía no usado; verificar flags con `codex exec --help`
timeout 600 codex exec "<prompt>" > docs/build/<tarea>.out 2>&1
```

**Esfuerzo máximo:** Nemotron → `-m "nvidia/nvidia/nemotron-3-ultra-550b-a55b#high"` (max/xhigh = unavailable). Codex → `-m gpt-5.6-terra -c model_reasoning_effort=ultra` (solo por flag; nunca tocar config ni pagos).
**Vigilar loops:** watcher `watch.sh <log>` (scratchpad de la sesión; recrear si falta): sale con STATUS=DONE / RATELIMIT / LOOP (mismo error ≥3 veces). En LOOP, el orquestador corrige él mismo el punto trabado (excepción autorizada a "no escribir código") y relanza.
**REGLA — margen de error alto ⇒ dividir:** si un agente da timeouts, tests falsos, muchos rojos o loops, partir la tarea en sub-tareas chicas (archivos disjuntos + criterio de listo verificable) y lanzar un agente por sub-tarea en paralelo. Compilaciones paralelas con `--artifacts-path .artifacts/<agente>`. Vigilar 429 al escalar. **Ahorro de tokens Claude (máxima prioridad):** verificaciones largas (cruzar campos, revisar archivos, leer logs largos) se delegan a un Nemotron verificador que imprima solo un veredicto corto; Claude solo lee tails/resúmenes de ≤15 líneas. **Nada pasa a ✅ sin evidencia verificada por mí** (build/test, sintaxis, campos cruzados vs modelos); si no, ⚠️.
**Pendiente de revisión:** `tests/Factory.Core.Tests/InitCommandTests.cs` reimplementa la lógica de init dentro del test en vez de llamar a `InitCommand` → test falso; pedir que lo reescriba.

Revisar con `tail -40 docs/build/<tarea>.out`. Buscar `429` / `Too Many Requests` / `quota` / `401`.

## Fases (entregables del PROMPT MAESTRO)

| Entregable | Estado |
|---|---|
| ARCHITECTURE.md | ✅ |
| docs/adr/ADR-001-pipeline-engine.md | ✅ |
| specs/001-pipeline-engine.md | ✅ |
| docs/RUNBOOK.md | ✅ |
| policies/*.rego (agent_permissions, review_severity, merge_gates) | ✅ |
| prompts/review/ 6 reviewers | ✅ |
| prompts/review/ 3 skeptics | ✅ |

> Tablero visual para el usuario: `docs/build/PROGRESO.md` — actualizarlo y mostrarlo cada vez que pida estado.
| Factory.sln + CLI compila y `factory --help` | ✅ (codex fix3: 0 errores, --help OK) |
| scripts/bootstrap.sh + bootstrap.ps1 | ⏳ |
| .github/workflows/factory.yml, Dockerfile, docker-compose.yml, README.md | ⏳ |
| prompts/spec, plan, build, verify, ship, learn | ⏳ (vacíos) |
| src/Factory.Agents (código) | ⏳ (solo csproj) |
| Auditoría AC-01..AC-10 vs src/ | ✅ `docs/build/AUDIT-AC.md`: OK 06,09 · PARTIAL 01,07,08 · MISSING 02,03,04,05,10 |

## Build roto — causa raíz

`Directory.Build.props` mete 15 `PackageReference` en TODOS los proyectos (incluidos tests). Con `TreatWarningsAsErrors` eso da NU1510 (System.Text.Json redundante) y NU1902/NU1903 (SQLitePCLRaw, OpenTelemetry.Api, System.IdentityModel.Tokens.Jwt vulnerables). Fix: mover cada paquete al csproj que lo usa, dejar el props sin paquetes. Preferir eso a bajar el audit.

## Agente corriendo ahora

- 1ª tanda (9:53): Nemotron cortado por timeout 600 sin informe; Codex movió paquetes props→csproj pero agregó Logging.Abstractions redundante (NU1510 en Learn/Orchestration/Review/Ship/Verify) y no pudo buildear (sandbox sin red → NU1900). **Codex no debe correr dotnet; verifico yo.**
- ✅ audit-nemotron2 y build-fix2-codex cerrados (sin 429). `dotnet build Factory.sln` = 0 errores (10:30).
- 🔄 Nemotron → AC MISSING/PARTIAL (`ac-impl-nemotron.out`). 🔄 Codex (`-m gpt-5.6-terra -c model_reasoning_effort=ultra`, solo por flag, NO tocar config/pagos de Codex) → infra + prompts de fases (`infra-codex.out`), sin tocar src/tests.
- Al retomar: `tail -40` de ambos `.out`; buscar 429/quota/limit → avisar rotación. Verificar build yo mismo con `dotnet build Factory.sln` (tail corto).
- Codex confirmado para usar: `codex exec -C <repo> -s workspace-write --skip-git-repo-check "<prompt>"` (el repo NO es git, por eso el skip). Para tareas de solo lectura: `-s read-only`.

## Pendientes (en orden)

0. **Nemotron 2ª tanda corriendo**: la 1ª (`ac-impl-nemotron.out`) dio timeout 124 tras escribir comandos/agents/demo + tests que no compilaban (13 errores). 2ª → arreglar errores, Verify.Tests al sln, ShipLearnOfflineTests, build+test → log `docs/build/ac-impl-nemotron2.out`. Al retomar: tail, 429, `dotnet build` + `dotnet test`, commitear SOLO si está verde.
   Antes: Auditoría y build hechos. Repo git: `origin` = github.com/TomasGervasoni/factoryAlpacatechAdaptadoAMiStack (branch main, primer push c28c03c). Codex ya no necesita `--skip-git-repo-check`. Commitear después de cada tarea verificada.
0b. ⛔ Codex SUSPENDIDO hasta nuevo aviso (sin cuota hasta 2027-01-11). No usar.
0z. ✅ CI verde (7221b29). 🔄 Nemotron w7: actions Node 24 + exit 1 de la demo offline en CI → `docs/build/w7-ci-polish.out` (prompt `w7-ci-polish.prompt.txt`; sin VEREDICTO = cortado, relanzar). Al terminar: build+test (y en Linux: docker sdk:11.0), commit, push, gh run watch, confirmar que no quede la anotación exit 1.
0c. (hecho) Corriendo en paralelo (#high): `learn-prompt-nemotron.out`, `bootstrap-review-nemotron.out`, `ci-docker-review-nemotron.out`.
0d. **Próxima ola (cuando termine nemotron2), 1 agente #high por fila, `--artifacts-path .artifacts/<n>`:** (a) reescribir InitCommandTests llamando a InitCommand real; (b) VerifyRunnerTests + Verify.Tests en sln; (c) ShipLearnOfflineTests verdes; (d) correr `demo --offline` y arreglar; (e) README final. Agregar `.artifacts/` a .gitignore.
1. Nemotron: implementar AC MISSING/PARTIAL según `docs/build/AUDIT-AC.md`.
2. [obsoleto, Codex suspendido] Codex compilaba con `dotnet build Factory.sln --no-restore` (sin red en sandbox).
3. Nemotron: 3 prompts de skeptics en `prompts/review/`.
4. Nemotron: bootstrap.sh / bootstrap.ps1.
5. Resto de ⏳ de la tabla.
6. No pisar archivos que deepseek esté editando (mirar mtime / COORDINATION.log antes).

## Convención de tareas (desde 2026-12-12)
Tareas `p<fase><letra>` con descripción al lado; prompt/salida en `logs/agents/`, resumen en `docs/build/LOG.md`; tablero de estado al final de cada reporte; máx 3 agentes a la vez. Fase 7 = pulido de CI. p7a = ex-w7.
Limpieza: cuando un software termina su paso por la factory (verificado + commit + push + CI verde), borrar sus `logs/agents/*.txt|*.out` y `docs/build/*.out`; en LOG.md queda solo el resumen de 1–2 líneas por tarea.
Tablero: columna "Fase factory → parte" (1 Spec…7 Learn, ↺ Fixer) + fila final "8 Estado (feedback)" con fase/parte actual y pregunta al usuario si hace falta. Guía del usuario: docs/FASES.md.
Modelos/esfuerzo por fase: tabla en docs/FASES.md (decidida por el orquestador 2026-12-13). Logs p7 limpiados.
PRIORIDAD ALTA (usuario): controles guards/ en Python para agentes — p9a en curso; p9b permisos opencode tras p8a; p9c verificación.
- REGLA: Codex suspendido hasta nuevo aviso del usuario (2026-12-13). Apoyo = Gemini CLI.
- REGLA (2026-12-13): el seguimiento de los agentes se reporta como recap corto de 1 párrafo con íconos (✅ 🔄 ⏳ ❌ 🪫 🛡️). Tabla completa solo si el usuario la pide o en el reporte final.

## ▶️ RETOMAR AQUÍ (2026-12-13, antes de /clear)
- Convenciones: tareas p<fase><letra> (memoria tareas-pfase-tablero); prompts en logs/agents/*.txt; resumen en docs/build/LOG.md; reportes = recap corto con íconos.
- TODO agente corre bajo control: `AGENT_TIMEOUT=2400 bash guards/run_agent.sh --task <id> --allow 'src/**' --allow 'tests/**' --allow 'Factory.sln' --base $(git rev-parse HEAD) -- <comando>`. Antes: árbol limpio (commitear prompts/LOG). NO editar archivos del repo mientras corre un agente (el control los marca).
- Ya hecho: guards/ (30 tests ✅, envoltorio arreglado), panel src/Factory.Dashboard (compila, SIN verificar), diseño Stitch en design/stitch/.
- Problema: Nemotron se corta por tiempo SIN escribir nada en tareas .NET multi-archivo (p7a, p8a, p9a, p8g, p8i). Regla: consultar/usar Gemini.
- Siguiente, en serie (de a uno, la PC se quedó sin memoria con 2 en paralelo):
  1. p8l (reintento de p8i): carpeta externa --repo → **Gemini** `timeout 2400 gemini --approval-mode auto_edit -p "$(cat logs/agents/p8l.txt)"` bajo guards; Gemini no compila: verificar con dotnet build/test (vía Nemotron verificador o yo con tail corto).
  2. p8h: campo "Carpeta del proyecto" en el panel (logs/agents/p8h.txt).
  3. p8j: interruptor "Permitir modificar archivos" (logs/agents/p8j.txt).
  4. p8b: verificar panel completo (logs/agents/p8b.txt; agregar carpeta externa + solo lectura/escritura).
  5. p8c: lanzador + acceso directo "Factory – Panel" en el escritorio (sin exe).
  6. p8k: guía de pruebas clic por clic (docs/PRUEBAS.md) para el usuario.
  7. Después: cambiar skeptic 3 de la factory (Codex → Gemini) en el código.
- Al terminar todo: avisar al usuario que pruebe con el ícono; luego limpiar logs (*.out) y commit/push.
