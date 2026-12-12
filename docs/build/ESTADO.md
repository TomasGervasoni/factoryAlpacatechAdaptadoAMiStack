# ESTADO — Orquestación de Seniority Factory

> Archivo de estado del orquestador (Claude Code). **Después de un /clear, leer esto primero.**
> Última actualización: 2026-12-12. Sin claves ni tokens en este archivo.

## Rol

- **Claude Code = orquestador.** No escribe código: reparte tareas a codex y nemotron, revisa resultados (tail corto, sin leer archivos enteros) y verifica con build/tests.
- **Trabajo pesado → Nemotron 3 Ultra** (opencode). Codex como alternativa.
- **deepseek** (opencode, chat del usuario) también escribe en el repo. Coordina con `COORDINATION.md` / `COORDINATION.log` (los reescribió deepseek; asumen Nemotron + DeepSeek con workstreams A/B).
- Si un agente tira **429 / quota / key inválida** → avisar al usuario "se acabó <agente>, rotá la clave" y **no reintentar en bucle**.

## Cómo lanzar agentes

Desde `seniority-factory/`, en Bash, en background, salida a `.out`:

```bash
# Nemotron 3 Ultra (opencode)
timeout 600 opencode run -m nvidia/nvidia/nemotron-3-ultra-550b-a55b "<prompt>" > docs/build/<tarea>.out 2>&1

# Codex (CLI en C:/Users/tomas/AppData/Roaming/npm/codex) — todavía no usado; verificar flags con `codex exec --help`
timeout 600 codex exec "<prompt>" > docs/build/<tarea>.out 2>&1
```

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
| prompts/review/ 3 skeptics | ⏳ |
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
- **Nemotron 3 Ultra** → auditoría AC-01..AC-10 relanzada (timeout 1500) → informe en `docs/build/AUDIT-AC.md`, log `docs/build/audit-nemotron2.out`.
- **Codex** → quitar Logging.Abstractions de esos 5 csproj → `docs/build/build-fix2-codex.out`. Después: `dotnet build Factory.sln` + `--help`.
- Al retomar: `tail -40` de ambos `.out`; buscar 429/quota/limit → avisar rotación. Verificar build yo mismo con `dotnet build Factory.sln` (tail corto).
- Codex confirmado para usar: `codex exec -C <repo> -s workspace-write --skip-git-repo-check "<prompt>"` (el repo NO es git, por eso el skip). Para tareas de solo lectura: `-s read-only`.

## Pendientes (en orden)

0. **Ningún agente corriendo.** Auditoría y build hechos. Propuesto al usuario: `git init` local (esperando respuesta). GitHub solo más adelante (workflow/Ship).
1. Nemotron: implementar AC MISSING/PARTIAL según `docs/build/AUDIT-AC.md`.
2. Codex compila con `dotnet build Factory.sln --no-restore` (sin red en sandbox).
3. Nemotron: 3 prompts de skeptics en `prompts/review/`.
4. Nemotron: bootstrap.sh / bootstrap.ps1.
5. Resto de ⏳ de la tabla.
6. No pisar archivos que deepseek esté editando (mirar mtime / COORDINATION.log antes).
