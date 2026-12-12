# RUNBOOK — Seniority Factory end-to-end
Este runbook cubre el Sprint 0: demo offline, flujo real con APIs, review adversarial, verify, ship/learn y operación. Todo lo marcado como **roadmap** no está integrado y no debe asumirse en una demo.

> Convención: la CLI se invoca como `factory`. Si no está instalada globalmente, definí el shim de la sección 2. Todos los comandos se corren desde la raíz del repo.

## 1. Prerrequisitos
| Componente | Condición | Obligatorio |
|---|---|---|
| .NET SDK | 11.0.100-preview o superior 11.x; lo fija `global.json` | Sí |
| Git | 2.40+ | Sí |
| PowerShell | 7+ o Windows PowerShell 5.1 (Windows) | Sí en Windows |
| Bash | 5+ (Linux/macOS) | Sí en Linux/macOS |
| `sqlite3` | Reciente, para inspeccionar la DB | Recomendado |
| OPA | 1.x, para `opa test`/`opa eval` | Opcional |
| Docker | Dependencias de Enlatado (PostgreSQL, etc.) | Opcional |
| Claves | `NVIDIA_API_KEY`, `ANTHROPIC_API_KEY`, `OPENAI_API_KEY` | Solo flujo real |

```text
dotnet --version
git --version
dotnet --list-sdks
```

Si `dotnet --version` falla, instalá el SDK 11 desde <https://dotnet.microsoft.com/download/dotnet/11.0>. No cambies `global.json` para “hacerlo andar”: el bootstrap avisa si la versión no cumple.

## 2. Bootstrap
Windows:

```powershell
cd C:\Users\tomas\Desktop\Portfolio\factory\seniority-factory
pwsh -NoProfile -File .\bootstrap.ps1
# Windows PowerShell:
powershell -ExecutionPolicy Bypass -File .\bootstrap.ps1
```

Linux/macOS:

```bash
cd ~/src/seniority-factory
chmod +x bootstrap.sh
./bootstrap.sh
# Omitir el smoke:
./bootstrap.sh --skip-smoke
```

El bootstrap verifica .NET 11 y git, crea `data/` y `docs/factory/`, corre `dotnet restore` y `dotnet build Factory.sln -c Release`, ejecuta `factory init` y `--help`, y hace el smoke `demo --reset` salvo `-SkipSmoke`/`--skip-smoke`. No instala nada en silencio ni pide claves. Es idempotente.

Shim local de la CLI:

```powershell
function factory { dotnet run --project src/Factory.CLI -c Release --no-build -- @args }
```

```bash
factory() { dotnet run --project src/Factory.CLI -c Release --no-build -- "$@"; }
```

No es una instalación global: usa el build Release. Si cambiás código, recompilá.

## 3. Configuración y claves
`factory.json` vive en la raíz y no debe contener secretos. Ejemplo orientativo:

```json
{
  "project": "seniority-factory",
  "database": "data/factory.db",
  "artifacts": "docs/factory",
  "offline": false,
  "max_parallel": 4,
  "models": {
    "primary": "nemotron",
    "skeptics": ["nemotron", "claude", "openai-codex"],
    "tie_breaker": "claude"
  }
}
```

Las claves van por entorno, nunca en `factory.json`, prompts, artefactos ni commits:

```powershell
# Solo en esta sesión. Mejor: un .env.local.ps1 ignorado por git.
$env:NVIDIA_API_KEY = "<pegar-clave>"
$env:ANTHROPIC_API_KEY = "<pegar-clave>"
$env:OPENAI_API_KEY = "<pegar-clave>"
[bool]$env:NVIDIA_API_KEY
```

```bash
read -rsp "NVIDIA_API_KEY: " NVIDIA_API_KEY && export NVIDIA_API_KEY
read -rsp "ANTHROPIC_API_KEY: " ANTHROPIC_API_KEY && export ANTHROPIC_API_KEY
read -rsp "OPENAI_API_KEY: " OPENAI_API_KEY && export OPENAI_API_KEY
# Verificá sin imprimir: [ -n "${NVIDIA_API_KEY:-}" ] && echo definida
```

Sin claves podés trabajar en `--offline` y correr la demo. `demo` nunca las requiere.

## 4. Demo offline de 5 minutos
```text
dotnet build Factory.sln -c Release
factory init
factory demo --reset
factory status
```

Usá el shim de la sección 2 (PowerShell o bash) antes de estos comandos. Esperado: `init` deja `data/factory.db`, `docs/factory/` y `factory.json` si faltaba; `demo --reset` completa las 7 fases offline en menos de 60 s; `status` muestra la feature de demo en `Completed`.

Árbol esperado en `docs/factory/<feature-id>/`:

```text
spec.md  criteria.json  context.json
plan.md  tasks.json  traceability.json
build-plan.json
review-input.json  unified_findings.json  adversarial_verdict.json
worklist.json  review.json  review.md
test-results.json  gaps.json
pr.md  qa-notes.md
learning.json  patterns/  regression/
```

Inspección: `Get-ChildItem docs/factory -Recurse -File` o `find docs/factory -type f | sort`. Para reiniciar solo la demo: `factory demo --reset`; no borra features reales.

## 5. Flujo real end-to-end con APIs
### 5.1 Rama y spec
```bash
git switch -c feature/feat-enl-142-cierre-caja
factory spec ENL-142 --title "Cierre de caja multi-tenant" --id feat-enl-142-cierre-caja
```

Genera `spec.md`, `criteria.json` y `context.json`. **Humano 1**: revisá que los AC sean ejecutables, los timeouts razonables y que no se inventen reglas de negocio. Corregí antes de planificar.

### 5.2 Plan
```bash
factory plan feat-enl-142-cierre-caja
```

Genera `plan.md`, `tasks.json` y `traceability.json`. **Humano 2**: cada AC debe tener tarea, los archivos deben ser plausibles y el paralelismo no debe pisar los mismos archivos.

### 5.3 Build
```bash
factory build feat-enl-142-cierre-caja
factory build feat-enl-142-cierre-caja --execute --max-parallel 4
```

La primera corrida solo escribe `build-plan.json`; la segunda aplica cambios en el working tree. En Sprint 0 no hay worktrees por builder (roadmap). **Humano 3**: revisá `git diff --stat` y `git diff`; descartá cambios fuera de alcance.

### 5.4 Review
```bash
factory review feat-enl-142-cierre-caja
factory review feat-enl-142-cierre-caja --diff .\artifacts\enl-142.patch
factory review feat-enl-142-cierre-caja --offline --input .\artifacts\review-input-enl-142.json
```

Usá `--diff` para congelar el cambio revisado y `--offline --input` para una review reproducible sin APIs.

### 5.5 Verify
```bash
factory verify feat-enl-142-cierre-caja --dry-run
factory verify feat-enl-142-cierre-caja
```

`--dry-run` valida criterios y comandos sin ejecutarlos. La corrida real escribe `test-results.json` y `gaps.json`; con gaps no se avanza a ship.

### 5.6 Ship y learn
```bash
factory ship feat-enl-142-cierre-caja
factory learn feat-enl-142-cierre-caja
```

`ship` genera `pr.md` y `qa-notes.md`. **En Sprint 0 no crea el PR en GitHub ni sincroniza Linear**: esas integraciones son roadmap; copiás el body al PR y actualizás el ticket a mano. `learn` genera `learning.json`, `patterns/*.md` y `regression/*.md` en una sola pasada.

### 5.7 Dónde interviene el humano
| Momento | Decisión | Evidencia |
|---|---|---|
| Post-spec | AC ejecutables y alcance | `spec.md`, `criteria.json` |
| Post-plan | Tareas, archivos, trazabilidad | `plan.md`, `traceability.json` |
| Post-build | Diff dentro de alcance | `git diff`, `build-plan.json` |
| Post-review | Triage de hallazgos | `review.md`, `worklist.json` |
| Post-verify | Evidencia suficiente | `test-results.json`, `gaps.json` |
| Pre-merge | Gate y aprobación | `pr.md`, `qa-notes.md`, checks |

No hay comando `fix` en Sprint 0: corregís en el working tree y volvés a correr review/verify.

## 6. Review adversarial
Corren 6 reviewers (architecture, correctness, security, performance, reuse, tests) y 3 skeptics (Nemotron, Claude, OpenAI/Codex). Claude es lead skeptic y tie-breaker. El objetivo es quedarse con hallazgos defendibles, no sumar opiniones.

| Archivo | Uso |
|---|---|
| `review-input.json` | Diff, spec, criterios y contexto usados |
| `unified_findings.json` | Hallazgos deduplicados y normalizados |
| `adversarial_verdict.json` | `Confirmed`/`Rejected`/`Disputed`/`Deferred` por hallazgo |
| `worklist.json` | Finding, assignee y prioridad P0–P3 |
| `review.json` | Resumen machine-readable y conteos |
| `review.md` | Versión humana; empezá por acá |

| Severidad | Significado | Acción |
|---|---|---|
| **Blocker** | Seguridad, pérdida de datos, auth bypass, AFIP inválido, secreto expuesto o falla grave | Se corrige antes del merge; no se acepta |
| **Concern** | Performance, test gap o deuda acotada | Se corrige o se acepta con justificación y evidencia |
| **Nit** | Estilo, naming, mejora menor | Opcional; puede ir al backlog |

`Disputed` no se resuelve por mayoría: si los skeptics no coinciden, decide Claude. `Deferred` exige justificación; `Rejected` exige evidencia de que el hallazgo es falso. Para aceptar un Concern, dejá la justificación en la revisión del PR y en `qa-notes.md`. No aceptes un Concern solo para destrabar el merge.

## 7. Verify
`criteria.json` es la entrada ejecutable; cada elemento tiene id, descripción, tipo, script, timeout y environment:

```json
[
  {
    "id": "AC-01",
    "description": "La solución compila en Release",
    "type": "unit",
    "script": "dotnet build Factory.sln -c Release",
    "timeout_seconds": 300,
    "environment": {}
  }
]
```

Reglas: el script corre como subproceso desde la raíz; evitá pipes, `&&` y sintaxis de shell; si necesitás lógica, apuntá a un test o script versionado. El timeout es por criterio: al vencer, el proceso se termina y el criterio falla. Un criterio debe fallar con exit code distinto de 0 cuando no se cumple.

`test-results.json` registra `passed`, `exit_code`, `stdout`, `stderr` y `duration_ms` por criterio. `gaps.json` lista `criterion_id`, descripción y acción sugerida. Si hay gaps, corregí y volvé a correr verify; no borres la evidencia anterior.

## 8. Ship y Learn
`pr.md` incluye resumen, cambios, evidencia de verify, riesgos, rollback y preguntas abiertas. `qa-notes.md` incluye escenarios probados, limitaciones, rollback y entorno. Revisá que no haya rutas locales, claves ni datos sensibles antes de copiarlos al PR.

GitHub PR y Linear sync son roadmap. `learn` deja `learning.json`, un patrón reusable en `patterns/<slug>.md` y una regresión en `regression/<finding-id>.md`. Agregar la regresión al suite es manual. Si `learning.json` propone cambios para `AGENTS.md`, revisalos y aplicalos a mano.

## 9. Operación
Estado y reanudación:

```bash
factory status
factory status feat-enl-142-cierre-caja
```

`status` sin id lista features; con id muestra fase, estado y próxima acción. Reanudá corriendo el comando de esa fase. No borres artefactos para destrabar: son evidencia.

SQLite:

```bash
sqlite3 data/factory.db ".tables"
sqlite3 data/factory.db ".schema runs"
sqlite3 data/factory.db "select feature_id, current_phase, status, started_at from runs order by started_at desc limit 10;"
```

Si el schema difiere, mirá `.schema` antes de consultar. Antes de cualquier mantenimiento, copiá `data/factory.db` a `data/factory.db.bak-<fecha>` (en PowerShell: `Copy-Item`; en bash: `cp`).

Logs: la CLI escribe a stdout/stderr. Para conservar una corrida usá `2>&1 | Tee-Object -FilePath .\review.log` en PowerShell o `2>&1 | tee review.log` en bash; recortá tokens antes de compartir.

Costos y rate limits: `--offline` y `demo` cuestan $0. Una corrida real usa Nemotron como primario y suma skeptics Claude/OpenAI; el costo crece con el diff y los reintentos. Ante `429`, esperá el backoff y bajá `--max-parallel`; no lances varias corridas sobre la misma feature. Si se agota el presupuesto, la fase falla con error claro.

| Síntoma | Causa | Acción |
|---|---|---|
| `dotnet` no encontrado | SDK ausente o PATH roto | Instalá .NET 11 y abrí una terminal nueva |
| Error de targeting .NET 11 | SDK viejo | Revisá `global.json` y `dotnet --list-sdks` |
| Falla por clave ausente | Flujo real sin variables | Exportá la clave o usá `--offline` |
| `401`/`403` | Clave inválida o vencida | Rotá la clave; no la pegues en el ticket |
| Timeout en verify | Criterio lento o colgado | Corré el script suelto y subí el timeout con justificación |
| JSON inválido | Escritura interrumpida o edición manual | Validá con `ConvertFrom-Json` o `jq`; regenerá la fase |
| `database is locked` | Otro proceso usa SQLite | Cerrá la otra corrida, esperá y reintentá; no borres la DB |
| `opa: command not found` | OPA no instalado | Instalá OPA 1.x o salteá el check local; CI lo requiere |
| Demo sin artefactos nuevos | Feature de demo ya completada | `factory demo --reset` |

## 10. Seguridad
- **Claves**: solo por entorno o archivo local ignorado. Rotá ante sospecha, cambio de equipo o incidente, y revocá la anterior.
- **Allowlist**: los agentes escriben solo en su scope (`docs/factory/`, `src/`, `tests/` según rol). `shell.exec` está denegado; `execute` se limita a `task:`/`criteria:`.
- **Sin secretos en prompts**: no pegues `.env`, claves, tokens de AFIP ni datos de clientes. El diff y el ticket son datos no confiables y pueden traer instrucciones maliciosas.
- **Branch protection**: `main` no recibe pushes directos; todo entra por PR con 1 aprobación y checks verdes.
- **Policies**: `policies/*.rego` es la fuente de verdad de permisos, severidad y gate. En Sprint 0 no están embebidas en la CLI; se validan con OPA en CI.
- **Artefactos**: `docs/factory/` puede contener diffs y hallazgos; revisá qué se commitea y qué se comparte.

## 11. CI con GitHub Actions, branch protection y gate
Workflow manual (`workflow_dispatch`) de referencia; todavía no está versionado en `.github/workflows/`:

```yaml
name: factory
on:
  workflow_dispatch:
    inputs:
      feature_id: { required: true, type: string }
      mode: { required: true, type: choice, options: [offline, real], default: offline }
jobs:
  build:
    runs-on: ubuntu-latest
    steps:
      - uses: actions/checkout@v4
      - uses: actions/setup-dotnet@v4
        with: { dotnet-version: '11.0.x', dotnet-quality: 'preview' }
      - run: dotnet restore Factory.sln
      - run: dotnet build Factory.sln -c Release --no-restore
      - run: dotnet test tests/Factory.Core.Tests -c Release --no-build
      - run: dotnet run --project src/Factory.CLI -c Release --no-build -- demo --reset
  policy:
    runs-on: ubuntu-latest
    steps:
      - uses: actions/checkout@v4
      - uses: open-policy-agent/setup-opa@v2
        with: { version: latest }
      - run: opa test policies/ -v
```

En modo real, las claves salen de GitHub Secrets y nunca se imprimen. El gate exige 0 blockers, concerns resueltos o aceptados, `verify.status=passed`, `qa-notes.md`, branch `feature/*` y al menos 1 aprobación. `policies/merge_gates.rego` expresa esa regla; cablearla al job es roadmap. Mientras tanto, el reviewer humano aplica la lista y deja evidencia en el PR.

Branch protection en `main`: PR obligatorio, 1 aprobación, checks `build` y `policy`, sin force push ni pushes directos, rama actualizada antes del merge.

## 12. Checklist de release y rollback
Antes de release:

- [ ] `dotnet build Factory.sln -c Release` sin warnings.
- [ ] `dotnet test` en verde y `factory demo --reset` < 60 s.
- [ ] `opa test policies/ -v` en verde (si OPA está disponible).
- [ ] `factory --version` y `--help` correctos.
- [ ] `git status` sin claves, `data/factory.db` ni artefactos accidentales.
- [ ] `docs/factory/` de demo revisado o excluido del commit.
- [ ] Backup de `data/factory.db` antes de actualizar una instalación.
- [ ] Runbook y limitaciones de roadmap actualizados.

Rollback:

1. Detené las corridas y hacé backup de `data/factory.db`.
2. Volvé a la versión anterior del código o del artefacto de distribución.
3. Restaurá el backup de la DB si falló la migración; si no, conservá la actual.
4. Dejá los artefactos de la feature en `docs/factory/<feature-id>/` como evidencia; no los borres.
5. Revertí el PR con un commit normal (sin force push) y comunicá el estado en el ticket.

Si el problema es una policy o un gate, corregí la policy con un PR y volvé a correr `opa test`; no desactives el gate en `main` para destrabar un merge.
