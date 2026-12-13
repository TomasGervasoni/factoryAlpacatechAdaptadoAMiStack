# p9 — Fase Diseño, pedido completo a la IA y paleta gris — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.
> **En este repo:** cada tarea la ejecuta Nemotron bajo `guards/run_agent.sh` con un prompt corto (`logs/agents/p9<x>.txt`) que copia la tarea. El agente NO commitea; Claude verifica (build + test + prueba del panel cuando toca) y commitea.

**Goal:** que la IA reciba el pedido completo del ticket y que los tickets "A medida" pasen por una fase Diseño (Stitch + reglas de diseño) que Tomás aprueba desde el panel antes de programar.

**Architecture:** un `PromptLibrary` carga los prompts de `prompts/` y se los pasa al agente como system prompt. El título y la descripción viajan en `Run.Metadata` hasta Spec. Una fase nueva `Design` (CLI `DesignCommand` + `DesignPhaseRunner`) llama a Stitch por consola mediante `IStitchClient`; el panel frena el pipeline después de Diseño hasta que Tomás aprueba o pide cambios. Review suma una auditoría visual.

**Tech Stack:** .NET (net11.0), xUnit, Spectre.Console.Cli, ASP.NET Core minimal API, HTML/CSS/JS plano, Node + `@google/stitch` CLI.

**Spec:** `docs/superpowers/specs/2026-12-13-p9-p12-design.md`

## Global Constraints

- Front generado y panel: HTML/CSS/JS plano, sin frameworks, **sin Tailwind por CDN**; los estilos de Stitch se pasan a CSS propio.
- Paleta del panel: fondo `#1a1b1e`, superficies `#222326` / `#2a2b2f`, hover `#2e3034`, activo `#33353a`, bordes `#303236` / `#404247`, texto `#ececee` / `#b4b6bc` / `#9a9ca3`, botón principal `#55575e` con texto `#ffffff`. Verde/ámbar/rojo solo para estados. Nada azul ni morado.
- `RunPhase.Design` se agrega **al final** del enum (después de `Failed`): la fase se guarda como int en SQLite.
- Resumen de skills `prompts/skills/reglas-diseno.md`: como máximo 10.000 caracteres (~2.500 tokens).
- Reglas de pagos (texto fijo, en `prompts/reglas/pagos-mercadopago.md`): precio y total en el servidor; aviso de pago verificado con la firma de MercadoPago; claves en variables de entorno; un pago no se procesa dos veces (idempotencia por id de pago); pruebas con cuentas y tarjetas de prueba de MercadoPago.
- Textos del panel en español rioplatense.
- Modos de ticket: `"medida"` (default) y `"base"`. Diseño corre solo en `"medida"` y sin `--offline`.

## Review Focus

1. Ticket con Descripción vacía → Spec usa solo el título y no falla (test en Task 3).
2. Sin `STITCH_API_KEY`, sin Node o Stitch con error → Diseño termina en modo "manual" con el prompt para pegar, nunca rompe el ticket (test en Task 9).
3. Ticket offline o modo `"base"` → Diseño se saltea sin llamar a Stitch (test en Task 9).
4. Ticket en solo lectura → las pantallas van a la carpeta de runs, nunca a la carpeta del proyecto (test en Task 9).
5. "Aprobar"/"Pedir cambios" cuando el ticket no está esperando → 409, sin romper el pipeline (test en Task 10).

---

### Task 1 (p9a): Paleta gris en el panel real

**Files:** Modify `src/Factory.Dashboard/wwwroot/index.html` (solo el bloque `:root` de las líneas 8-42 y colores azules sueltos).

- [ ] Step 1: en `:root`, mapear: `--bg-canvas #1a1b1e`, `--bg-surface #222326`, `--bg-elevated #2a2b2f`, `--bg-hover #2e3034`, `--bg-active #33353a`, `--border-subtle #303236`, `--border-strong #404247`, `--text-primary #ececee`, `--text-secondary #b4b6bc`, `--text-muted #9a9ca3`, `--accent-blue #55575e`, `--accent-blue-soft rgba(180,182,188,0.14)`, `--accent-blue-border rgba(180,182,188,0.42)` (se mantienen los nombres de variable).
- [ ] Step 2: `grep -niE "#3b82f6|#2563eb|59, ?130, ?246|#60a5fa|#93c5fd" index.html` debe dar 0 resultados fuera de `:root`; reemplazar los que haya por `var(--accent-blue)` / `var(--accent-blue-soft)`.
- [ ] Step 3: verificación JS: extraer `<script>` a `.artifacts/p9a/panel.js` y `node --check` (mismo comando que p8j2b). Expected: sin errores.
- [ ] Step 4: Claude levanta el panel, saca captura y la manda al celular; commit.

### Task 2 (p9b): Prompts desde archivo

**Files:** Create `src/Factory.Core/Services/PromptLibrary.cs`; Modify `src/Factory.Agents/ModelRouterAgent.cs`, `src/Factory.CLI/Program.cs`, `src/Factory.Dashboard/Program.cs`; Test `tests/Factory.Core.Tests/PromptLibraryTests.cs`, `tests/Factory.Agents.Tests/ModelRouterAgentSystemPromptTests.cs`.

**Interfaces — Produces:**
- `public sealed class PromptLibrary(string promptsRoot)` con `string Load(string relativePath)` (devuelve `""` si no existe; ej. `Load("spec/system.md")`) y `static string FindRoot(string startDir)` (sube carpetas hasta encontrar `Factory.sln` y devuelve `<esa carpeta>/prompts`; si no encuentra, `Path.Combine(startDir, "prompts")`). Config opcional `Factory:PromptsPath` gana sobre `FindRoot`.
- Registrado como singleton en ambos `Program.cs`.
- `ModelRouterAgent`: si `context["system_prompt"]` es string no vacío, el system prompt es ese texto + "\n\n" + la línea actual (feature/run).

- [ ] Step 1: tests `Load_ReturnsFileContent`, `Load_MissingFile_ReturnsEmpty`, `FindRoot_FindsFolderWithSln` (carpeta temporal con `Factory.sln` y `prompts/`), `SystemPrompt_UsesContextSystemPrompt` (fake `IModelRouter` que captura el system prompt: contiene el texto pasado y `feature`).
- [ ] Step 2: correr, ver que fallan. Step 3: implementar. Step 4: `dotnet test Factory.sln --artifacts-path .artifacts/p9b` verde.

### Task 3 (p9c): El pedido llega a la IA

**Files:** Modify `src/Factory.CLI/Commands/SpecCommand.cs`, `src/Factory.Orchestration/PhaseRunners/SpecPhaseRunner.cs`; Test `tests/Factory.Core.Tests/SpecPromptTests.cs` (o el proyecto de tests de Orchestration si existe).

**Interfaces:**
- Consumes: `PromptLibrary` (Task 2).
- Produces: `SpecSettings.Description` (`--description`, string?) y `SpecSettings.Mode` (`--mode`, default `"medida"`). `SpecCommand` guarda en `run.Metadata`: `"title"`, `"description"`, `"mode"` antes de ejecutar el runner. `SpecPhaseRunner` arma el prompt con: título, descripción (si hay), modo, y pone `context["system_prompt"] = prompts.Load("spec/system.md")`.

- [ ] Step 1: tests con fake `IAgent` que captura prompt y context: `Prompt_IncludesTitleAndDescription` (título "Tienda online de ropa", descripción "pago con MercadoPago" → ambos en el prompt); `Prompt_EmptyDescription_UsesTitleOnly` (no lanza, contiene el título); `Context_HasSpecSystemPrompt`.
- [ ] Step 2-4: fallan → implementar → verdes (`--artifacts-path .artifacts/p9c`).

### Task 4 (p9d): Panel — Descripción y Modo (C#)

**Files:** Modify `src/Factory.Dashboard/DashboardState.cs`, `src/Factory.Dashboard/Program.cs`, `src/Factory.Dashboard/TicketPipeline.cs`.

**Interfaces — Produces:** `CreateTicketRequest` suma `string? Description`, `string? Mode`; `TicketJob.Description`, `TicketJob.Mode` (null/vacío → `"medida"`; cualquier otro valor que no sea `"base"` → 400 con mensaje "Modo inválido"); ambos en `TicketListItem` y `TicketDetail`; `RunSpecAsync` pasa `Description` y `Mode` a `SpecSettings`.

- [ ] Step 1: build + test verdes (`.artifacts/p9d`). Step 2: Claude prueba POST /api/tickets con `description` y `mode` y ve que vuelven en el detalle.

### Task 5 (p9e): Panel — Descripción y Modo (HTML)

**Files:** Modify `src/Factory.Dashboard/wwwroot/index.html` (modal `#newTicketForm` ~línea 1125, handler submit ~línea 1508, encabezado del detalle ~línea 1330).

- [ ] Step 1: textarea `id="inputDescription"` (6 renglones, label "Descripción", ayuda "Pegá acá tu pedido completo. Se usa en Spec y Diseño.") después del Título.
- [ ] Step 2: selector de modo: dos `<button type="button" aria-pressed>` "A medida" (default) / "Base común" con su texto de ayuda de la maqueta; guardar el valor en un `<input type="hidden" id="inputMode">`.
- [ ] Step 3: mandar `description` y `mode` en `apiPost("/api/tickets", ...)`; en el detalle mostrar badge "A medida"/"Base común" junto al badge de IA.
- [ ] Step 4: `node --check` del JS extraído (`.artifacts/p9e`); Claude prueba en el panel y manda captura.

### Task 6 (p9f): Skills y reglas (contenido, sin código)

**Files:** Create `prompts/skills/impeccable/`, `prompts/skills/taste-skill/`, `prompts/skills/emil-kowalski/` (si se encuentra), `prompts/skills/LICENCIAS.md`, `prompts/skills/reglas-diseno.md`, `prompts/reglas/pagos-mercadopago.md`, `prompts/design/system.md`.

- [ ] Step 1: bajar con `git clone --depth 1` a una carpeta temporal fuera del repo: `https://github.com/pbakaus/impeccable` y `https://github.com/Leonxlnx/taste-skill`; buscar la skill de Emil Kowalski en GitHub (usuario `emilkowalski`); si no aparece, anotarlo en LICENCIAS.md y seguir.
- [ ] Step 2: copiar a `prompts/skills/<nombre>/` solo los `SKILL.md` y referencias de texto, **si la licencia lo permite**; en `LICENCIAS.md` anotar repo, licencia y commit. Si no lo permite, no copiar.
- [ ] Step 3: escribir `reglas-diseno.md` (≤ 10.000 caracteres) con secciones fijas: `## Antes de diseñar`, `## Tipografía`, `## Color y contraste`, `## Espaciado y layout`, `## Movimiento`, `## Celular`, `## Anti-patrones de IA (prohibido)`, `## Lista de auditoría` (ítems verificables, uno por línea, empezando con `- [ ]`), `## Stack` (HTML/CSS/JS plano, CSS propio con variables, sin Tailwind por CDN, archivos chicos, comentarios del por qué).
- [ ] Step 4: escribir `pagos-mercadopago.md` con las 5 reglas de Global Constraints y cómo se verifica cada una en Review.
- [ ] Step 5: escribir `prompts/design/system.md`: rol de diseñador senior, entrada (spec + fichas + reglas), salida = pedido para Stitch en inglés con pantallas numeradas.
- [ ] Step 6: verificación: `wc -c prompts/skills/reglas-diseno.md` ≤ 10000; `grep -c "^- \[ \]" reglas-diseno.md` ≥ 15.

### Task 7 (p9g): Build y Review usan las reglas

**Files:** Modify `src/Factory.Orchestration/PhaseRunners/BuildPhaseRunner.cs`, `src/Factory.Orchestration/PhaseRunners/SpecPhaseRunner.cs`, `src/Factory.Review/AdversarialReviewEngine.cs`; Create `src/Factory.Core/Services/RuleSelector.cs`; Test `tests/Factory.Core.Tests/RuleSelectorTests.cs`.

**Interfaces — Produces:** `public static class RuleSelector` con `bool IsFrontTask(string type, string[] files)` (true si `type` es `"frontend"`/`"ui"` o algún archivo termina en `.html`, `.css`, `.js`) y `bool MentionsPayments(string text)` (case-insensitive: `pago`, `pagos`, `mercadopago`, `mercado pago`, `checkout`, `payment`). Build agrega `reglas-diseno.md` al `system_prompt` en tareas de front y `pagos-mercadopago.md` si el spec menciona pagos; Spec y Review agregan `pagos-mercadopago.md` con el mismo criterio.

- [ ] Step 1: tests `IsFrontTask` (`.css` → true; `.cs` → false; type `"frontend"` → true) y `MentionsPayments` ("Pago con MercadoPago" → true; "catálogo" → false).
- [ ] Step 2-4: fallan → implementar → verdes (`.artifacts/p9g`).

### Task 8 (p9h): Cliente de Stitch

**Files:** Create `src/Factory.Integrations/Stitch/IStitchClient.cs`, `src/Factory.Integrations/Stitch/StitchCliClient.cs`, `docs/build/stitch-cli.md`; Test `tests/Factory.Core.Tests/StitchCliClientTests.cs`.

**Interfaces — Produces:**
- `public interface IStitchClient { bool IsConfigured { get; } Task<StitchResult> GenerateAsync(string prompt, string outDir, CancellationToken ct); }`
- `public sealed record StitchResult(bool Ok, string[] Screens, string[] Images, string? Error);` (rutas relativas a `outDir`).
- `StitchCliClient(string? apiKey, Func<ProcessStartInfo, Task<(int Exit, string Out, string Err)>> run)`: `IsConfigured = !string.IsNullOrWhiteSpace(apiKey)`; corre `npx -y @google/stitch ...` con la clave en la variable de entorno `STITCH_API_KEY` (nunca en argumentos). Timeout 10 min.

- [ ] Step 1: prueba corta a mano (sin clave alcanza para ver `--help`): anotar en `docs/build/stitch-cli.md` los comandos exactos para generar una pantalla desde un prompt y bajar HTML + captura.
- [ ] Step 2: tests con `run` falso: `NotConfigured_WhenNoKey`; `Generate_NonZeroExit_ReturnsOkFalseWithError`; `Generate_KeyGoesInEnvironment_NotInArgs`.
- [ ] Step 3-4: implementar → verdes (`.artifacts/p9h`).

### Task 9 (p9i): Fase Diseño

**Files:** Modify `src/Factory.Core/Models/Run.cs` (agregar `Design` al final del enum); Create `src/Factory.Orchestration/PhaseRunners/DesignPhaseRunner.cs`, `src/Factory.CLI/Commands/DesignCommand.cs`; Modify `src/Factory.CLI/Program.cs` (registrar `design` y `IStitchClient`); Test `tests/Factory.Core.Tests/DesignPhaseRunnerTests.cs`.

**Interfaces:**
- Consumes: `IStitchClient` (Task 8), `PromptLibrary` (Task 2), `RepoContext.ReadOnly`, `run.Metadata["mode"]` (Task 3).
- Produces: `DesignSettings { FeatureId, Offline }`; artefactos de fase `design`: `stitch-prompt.md` siempre, `manifest.json` = `{ "status": "generated"|"manual"|"skipped", "screens": [...], "images": [...], "error": string|null }`. Pantallas en `<repo>/design/` o, en solo lectura, en `<runs>/<runId>/design/`.

- [ ] Step 1: tests con fakes: `Offline_Skips` (status `skipped`, Stitch no se llama); `ModeBase_Skips`; `NoKey_ManualWithPrompt` (status `manual`, existe `stitch-prompt.md`); `StitchError_ManualNotFailure` (PhaseResult.Success true, status `manual`, error guardado); `ReadOnly_WritesToRunsDir_NotRepo` (hash de la carpeta del proyecto igual antes y después).
- [ ] Step 2-4: fallan → implementar → verdes (`.artifacts/p9i`).

### Task 10 (p9j): Panel — Diseño con aprobación (C#)

**Files:** Modify `src/Factory.Dashboard/TicketPipeline.cs`, `src/Factory.Dashboard/DashboardState.cs`, `src/Factory.Dashboard/Program.cs`; Test `tests/Factory.Integration.Tests/DesignApprovalTests.cs`.

**Interfaces — Produces:**
- Pipeline: Spec → Plan → **Design** → (espera) → Build → ... Design usa `RunCommandPhaseAsync` con `DesignCommand`.
- `TicketJob.WaitForDesignAsync(CancellationToken)` devuelve `DesignDecision(bool Approved, string? Comment)`; estado `"awaiting_design"` mientras espera.
- `POST /api/tickets/{id}/design/approve` → 200; `POST /api/tickets/{id}/design/changes` body `{ comment }` → 200 y vuelve a correr Design con el comentario agregado al prompt; ambos → **409** si el ticket no está en `awaiting_design`.
- `GET /api/tickets/{id}/design/files/{name}` sirve HTML/PNG de la carpeta de diseño del ticket (solo nombres del manifest; nada de `..`).
- `TicketDetail` suma `Design { status, screens[], images[] }`.

- [ ] Step 1: tests: `Approve_WhenNotWaiting_Returns409`; `Approve_ContinuesToBuild`; `Changes_RerunsDesignWithComment`; `Files_RejectsPathTraversal` (`..%2Fsecret` → 400/404).
- [ ] Step 2-4: fallan → implementar → verdes (`.artifacts/p9j`).

### Task 11 (p9k): Panel — tarjeta de Diseño (HTML)

**Files:** Modify `src/Factory.Dashboard/wwwroot/index.html`.

- [ ] Step 1: en el detalle, fase "Diseño" en la fila de fases (ámbar mientras espera).
- [ ] Step 2: tarjeta "Fase Diseño" como en la maqueta: miniaturas (`<img>` de `/design/files/...`), nombre de cada pantalla, botones **Pedir cambios** (abre textarea + enviar) y **Aprobar diseño**; en modo `manual` muestra el prompt con botón **Copiar prompt para Stitch**.
- [ ] Step 3: `node --check` (`.artifacts/p9k`); Claude prueba con un ticket offline=false sin clave (modo manual) y manda captura.

### Task 12 (p9l): Revisión visual en Review

**Files:** Modify `src/Factory.Review/AdversarialReviewEngine.cs`; Test `tests/Factory.Review.Tests/DesignAuditTests.cs`.

**Interfaces — Produces:** si hay `design/manifest.json` con status `generated` o aprobado, Review agrega una pasada "auditoría visual": manda al agente la lista de auditoría de `reglas-diseno.md` + HTML/CSS construido + HTML de las pantallas aprobadas; modelo `claude` si existe `ANTHROPIC_API_KEY`, si no el de siempre. Cada ítem fallado es un hallazgo con severidad `medium` en el formato de hallazgos actual.

- [ ] Step 1: tests con fake agent: `NoDesign_NoAudit`; `WithDesign_AddsAuditFindings`; `UsesClaude_WhenKeyPresent` (fake router registra el modelo pedido).
- [ ] Step 2-4: fallan → implementar → verdes (`.artifacts/p9l`).

---

## Orden de ejecución

p8j2a → p8j2b → p9a → p9b → p9c → p9d → p9e → p9f → p9g → p9h → p9i → p9j → p9k → p9l → p8m → p8b → p8k. Cada tarea: árbol limpio, prompt en `logs/agents/`, guard, verificación de Claude, commit. Captura al celular en las tareas que cambian el panel.

**Bloqueo conocido:** Stitch real necesita `STITCH_API_KEY` (la crea Tomás en la web de Stitch). Sin clave todo funciona en modo "manual".
