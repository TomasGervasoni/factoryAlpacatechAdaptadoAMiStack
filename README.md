# Seniority Factory

> Repositorio iniciado como `factoryAlpacatechAdaptadoAMiStack`.

Seniority Factory es un orquestador interno, offline-first y multiagente para
llevar una feature desde un ticket hasta evidencia de entrega: **spec → plan →
build → review → verify → ship → learn**. Sus artefactos quedan versionados en
`docs/factory/<feature-id>/`; SQLite solo indexa el estado operativo.

## Quickstart

Necesitás el SDK indicado en [global.json](global.json), Git y acceso a NuGet
para el primer restore. OPA y GitHub CLI (`gh`) son opcionales en desarrollo
local; CI instala OPA para validar las políticas.

Desde la raíz del repositorio, ejecutá el bootstrap adecuado. Ambos scripts son
idempotentes: comprueban prerrequisitos, crean `data/` y `docs/factory/`, y
corren restore, build Release y tests.

```powershell
pwsh -NoProfile -File .\scripts\bootstrap.ps1
```

```bash
bash ./scripts/bootstrap.sh
```

Para usar la CLI sin instalarla globalmente:

```powershell
function factory { dotnet run --project src/Factory.CLI -c Release --no-build -- @args }
factory --help
```

```bash
factory() { dotnet run --project src/Factory.CLI -c Release --no-build -- "$@"; }
factory --help
```

Probá primero el flujo determinista y sin claves:

```text
factory init
factory demo --reset
factory status
```

No pongas claves en `factory.json`, prompts ni artefactos. Las integraciones de
modelos reciben sus credenciales exclusivamente mediante variables de entorno.

## Comandos principales

```text
factory init [--force] [--offline] [--data-path <dir>]
factory spec <TICKET> --title "<título>" [--id <feature-id>] [--offline] [--data-path <dir>]
factory plan <FEATURE_ID> [--offline] [--data-path <dir>]
factory build <FEATURE_ID> [--execute] [--max-parallel N] [--offline] [--data-path <dir>]
factory review <FEATURE_ID> [--diff <archivo.patch>] [--input <review-input.json>] [--offline] [--data-path <dir>]
factory verify <FEATURE_ID> [--dry-run] [--offline] [--data-path <dir>]
factory ship <FEATURE_ID> [--offline] [--data-path <dir>]
factory learn <FEATURE_ID> [--offline] [--data-path <dir>]
factory status [FEATURE_ID] [--offline] [--data-path <dir>]
factory demo [--reset] [--offline] [--data-path <dir>] [--ticket <id>] [--title <título>]
factory resume <RUN_ID> [--offline] [--data-path <dir>]
factory run <FEATURE_ID> [--start-phase <fase>] [--end-phase <fase>] [--offline] [--data-path <dir>]
```

El build sin `--execute` genera el plan de ejecución (dry-run). Antes de ship,
verify debe producir evidencia sin gaps o contar con un waiver humano explícito.
Todos los comandos aceptan `--offline` para ejecutar sin llamadas a APIs y
`--data-path` para sobrescribir la ruta de datos.

## Arquitectura en breve

`Factory.CLI` compone los módulos. `Factory.Core` define contratos y modelos;
`Factory.Orchestration` mantiene la máquina de estados y el almacenamiento;
las fases especializadas producen artefactos y no se saltan gates. La revisión
combina seis lentes aislados con escépticos adversariales, y verify ejecuta los
criterios aceptados como scripts con timeout.

| Área | Responsabilidad |
| --- | --- |
| `Factory.Core` | Dominio, contratos y configuración sin infraestructura concreta |
| `Factory.Orchestration` | Pipeline, transiciones, estado SQLite y demo |
| `Factory.Agents` | Router de modelos, clientes HTTP y carga de prompts |
| `Factory.Review` / `Factory.Verify` | Hallazgos adversariales y criterios ejecutables |
| `Factory.Ship` / `Factory.Learn` | PR/QA notes, patrones y regresiones |
| `policies/` | Permisos, severidad y gates expresados en Rego |

La explicación completa de límites y dependencias está en
[ARCHITECTURE.md](ARCHITECTURE.md). La primera feature dogfooded se especifica
en [specs/001-pipeline-engine.md](specs/001-pipeline-engine.md), y la guía
operativa está en [docs/RUNBOOK.md](docs/RUNBOOK.md). Para las convenciones de
prompts de review, consultá [prompts/review/README.md](prompts/review/README.md).

## CI y contenedor

GitHub Actions restaura, compila Release con warnings como errores, ejecuta los
tests y valida `policies/` con OPA. El smoke `factory demo --offline` permanece
no bloqueante mientras se termina ese contrato de CLI.

Para construir y ejecutar la imagen sin root:

```bash
docker compose build
docker compose run --rm factory --help
```

El volumen nombrado `factory-data` conserva el estado de `data/` entre
contenedores. Para una ejecución concreta, reemplazá `--help` por el comando de
la CLI, por ejemplo `docker compose run --rm factory status`.