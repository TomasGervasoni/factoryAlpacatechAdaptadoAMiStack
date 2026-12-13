# ESTADO — Orquestación de Seniority Factory

> Archivo de estado del orquestador (Claude Code). **Después de un /clear, leer esto primero.**
> Última actualización: 2026-12-13 04:35. Sin claves ni tokens en este archivo.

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

## ▶️ RETOMAR AQUÍ (2026-12-13 ~04:30, antes de /clear)
- **Solo Nemotron** (usuario: "si Gemini se acabó ya está"). Gemini sin cuota (free tier 20/día). Codex suspendido. Claude acompaña: prompts chicos con archivos/líneas exactos + "NO explores", partir tareas, verificar yo con build+test (tail corto) y smoke real cuando toque el panel.
- Lanzar: `AGENT_TIMEOUT=1800 bash guards/run_agent.sh --task <id> --allow '<globs>' --base $(git rev-parse HEAD) -- opencode run -m nvidia/nvidia/nemotron-3-ultra-550b-a55b "$(cat logs/agents/<id>.txt)" > logs/agents/<id>.out 2>&1` (background). Árbol limpio antes; NO editar el repo mientras corre. Guard ahora da FALLA (exit 2) si el agente falla/se corta.
- Hecho y commiteado: p8l1–p8l3 (`--repo`, RepoPath en SQLite, builder solo escribe dentro del proyecto), p8h1 (panel: carpeta por ticket, smoke 7/7 fases OK), p8h2 (campo Carpeta en pantalla; Nemotron se cortó a 1800 s sin escribir en el HTML grande → lo hizo Claude, JS verificado con node --check).
- Smoke del panel: `dotnet run --project src/Factory.Dashboard --artifacts-path .artifacts/claude --no-build` (bg) → POST http://127.0.0.1:5080/api/tickets {ticket,title,offline:true,repo}. Parar por task id. Borrar docs/factory (ignorado) no hace falta.
- **Siguiente, en serie (prompts ya en logs/agents/):**
  1. ✅ p8c — ícono listo: "Factory - Panel" y "Factory - Cerrar panel" en el escritorio (probados por Claude). Nemotron dejó 2 bugs ($root dos niveles arriba, $pid reservado) → arreglados por Claude.
  2. p8j1 — solo lectura núcleo+CLI (allow 'src/**' 'tests/**').
  3. p8j2 — solo lectura en el panel (allow 'src/Factory.Dashboard/**').
  4. p8m — escapar markup Spectre en src/Factory.CLI/Commands (allow 'src/Factory.CLI/**').
  5. p8b — verificar panel completo (logs/agents/p8b.txt; agregar carpeta externa + solo lectura).
  6. p8k — guía de pruebas clic por clic docs/PRUEBAS.md.
  7. Después: skeptic 3 de la factory Codex → Gemini/Nemotron en el código.
- Al terminar todo: limpiar logs (*.out) y commit/push.
- ✅ p8j1 verificado por Claude (build 0 errores, 79 tests verdes) y commiteado (415447d).
- ✅ p8j2a + p8j2b (panel en solo lectura por defecto, interruptor "Permitir modificar archivos"): verificados, smoke 7/7 con carpeta intacta, commiteados.
- 🛠️ Guard arreglado: leía git en cp1252 y se caía con emojis → ahora UTF-8 (30 tests del guard OK).
- ✅ p9a (gris) y p9b (PromptLibrary, system prompt desde archivo; 86 tests). **Ahora: p9c, después p9n → p10a → p9o1-3 → resto de p9 según docs/superpowers/plans/2026-12-13-p9-diseno-plan.md** (p9a…p9l, prompts en logs/agents/p9*.txt). Después p8m → p8b → p8k.
- Pendiente usuario: crear STITCH_API_KEY; decidir acceso remoto (recomendé Tailscale, opción A; necesita 10 min frente a la PC por permisos de admin).
- Maqueta del panel p9-p12 (4 pantallas, aprobada por el usuario con los agregados "Aprobar diseño" y "PDF para el cliente"): https://claude.ai/artifact/Lte7CrKSKC5ZdEvRdJoiHk

## 💡 Próximo bloque (p9+, en charla de diseño con el usuario, 2026-12-13)
- Meta del usuario: usar la factory para sacar en serie software para locales (venta al público + tienda online), stack **.NET + HTML/CSS/JS**, código legible porque lo repasa con su "jefe de aprendizaje", desplegado gratis.
- p9 Diseño — **elegido camino A (automático)**: fase nueva "Diseño" entre Plan y Build → Stitch CLI (`@google/stitch`, clave propia) genera pantallas en `design/`; skills impeccable + taste-skill (+ Emil Kowalski, falta link) resumidas en `prompts/skills/`; Claude (API) decide diseño y hace revisión visual final; Tailwind de Stitch → CSS propio; reglas de pagos seguros MercadoPago (precio en servidor, webhook con firma, claves en env, idempotencia, cuentas de prueba).
- Ideas nuevas a diseñar después, una por vez: biblioteca de referencias (imágenes/videos → Codex lee imágenes, video = sacar cuadros), producto base POS + tienda, despliegue gratis.
- Respuestas del usuario: todo usable desde el panel y avisarle al terminar cada parte. Referencias por **link de Instagram** (reels de diseño web). Dos modos de ticket: **A medida** (preferido, con Diseño) y **Base común** (rápido). Despliegues gratis pero **monitoreados**: consumo vs límite gratis + tabla de costos de planes pagos para mostrarle al cliente.
- Orden propuesto (falta OK del usuario): resto p8 → p9 Diseño (+Descripción +Modo) → p10 Referencias → p11 Base común → p12 Despliegues.
