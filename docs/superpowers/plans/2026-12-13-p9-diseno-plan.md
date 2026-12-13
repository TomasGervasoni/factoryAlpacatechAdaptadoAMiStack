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
6. NVIDIA devuelve 429 con varios auditores a la vez → reintenta con espera, respeta máximo 3 en paralelo, y un auditor caído no tira la auditoría (tests en Task 13).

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

- [ ] Step 1: bajar con `git clone --depth 1` a una carpeta temporal fuera del repo: `https://github.com/pbakaus/impeccable`, `https://github.com/Leonxlnx/taste-skill` y `https://github.com/nextlevelbuilder/ui-ux-pro-max-skill` (MIT; copiar también sus datos y su script de búsqueda, y anotar en `docs/build/ui-ux-pro-max.md` el comando exacto para buscar estilo, paleta y tipografía por rubro); buscar la skill de Emil Kowalski en GitHub (usuario `emilkowalski`); si no aparece, anotarlo en LICENCIAS.md y seguir.
- [ ] Step 1b: por cada skill, escribir `prompts/skills/<nombre>/auditor.md` (≤ 8.000 caracteres): rol de auditor de esa skill, qué mirar, y salida obligatoria = lista JSON de `{ "gravedad": "grave|media|leve", "regla", "evidencia", "arreglo" }`. Más `prompts/skills/referencias/auditor.md`, `prompts/reglas/pagos-auditor.md`, `prompts/design/director.md` (escribe `brief.md` a partir de spec + fichas + resultados de UI UX Pro Max) y `prompts/design/juez.md` (junta, deduplica, ordena).
- [ ] Step 2: copiar a `prompts/skills/<nombre>/` solo los `SKILL.md` y referencias de texto, **si la licencia lo permite**; en `LICENCIAS.md` anotar repo, licencia y commit. Si no lo permite, no copiar.
- [ ] Step 3: escribir `reglas-diseno.md` (≤ 10.000 caracteres) con secciones fijas: `## Antes de diseñar`, `## Tipografía`, `## Color y contraste`, `## Espaciado y layout`, `## Movimiento`, `## Celular`, `## Anti-patrones de IA (prohibido)`, `## Lista de auditoría` (ítems verificables, uno por línea, empezando con `- [ ]`), `## Stack` (HTML/CSS/JS plano, CSS propio con variables, sin Tailwind por CDN, archivos chicos, comentarios del por qué).
- [ ] Step 4: escribir `pagos-mercadopago.md` con las 5 reglas de Global Constraints y cómo se verifica cada una en Review.
- [ ] Step 5: escribir `prompts/design/system.md`: rol de diseñador senior, entrada (spec + fichas + reglas), salida = pedido para Stitch en inglés con pantallas numeradas.
- [ ] Step 6: verificación: `wc -c prompts/skills/reglas-diseno.md` ≤ 10000; `grep -c "^- \[ \]" reglas-diseno.md` ≥ 15; cada `auditor.md` ≤ 8000 caracteres y contiene `"gravedad"`.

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

### Task 13 (p9m): Motor de auditores (sub-agentes en paralelo + juez) — va ANTES de Task 9

**Files:** Create `src/Factory.Review/Audit/AuditPanel.cs`, `src/Factory.Review/Audit/AuditModels.cs`; Test `tests/Factory.Review.Tests/AuditPanelTests.cs`.

**Interfaces — Produces:**
- `public sealed record AuditFinding(string Gravedad, string Regla, string Evidencia, string Arreglo, string Auditor);`
- `public sealed record AuditorSpec(string Name, string PromptPath);` (ruta relativa a `PromptLibrary`)
- `public sealed record AuditReport(IReadOnlyList<AuditFinding> Findings, IReadOnlyList<string> CaidosAuditors, int Graves, int Medias, int Leves);`
- `public sealed class AuditPanel(IAgentFactory agents, PromptLibrary prompts, int maxParallel = 3)` con `Task<AuditReport> RunAsync(IReadOnlyList<AuditorSpec> auditors, string material, CancellationToken ct)`: un agente por auditor, `system_prompt` = su `auditor.md`, prompt = `material`; `SemaphoreSlim(maxParallel)`; ante error con "429" reintenta 3 veces esperando 2/4/8 s (la espera es inyectable para tests); si sigue fallando, el auditor va a `CaidosAuditors`; al final el juez (`design/juez.md`) deduplica por `Regla`+`Evidencia`.
- Usar la fábrica de agentes que ya existe en `src/Factory.Agents/AgentFactory.cs` (ver su firma) en vez de `IAgentFactory` si el nombre difiere.

- [ ] Step 1: tests con agentes falsos: `RunsAllAuditors_ReturnsMergedFindings`; `RespectsMaxParallel` (contador de concurrencia nunca > 3 con 6 auditores); `Retries429_ThenSucceeds`; `AuditorFails_MarkedCaido_OthersKept`; `Dedupes_SameRuleAndEvidence`; `Counts_GravesMediasLeves`.
- [ ] Step 2-4: fallan → implementar → verdes (`.artifacts/p9m`).

### Task 9 (p9i): Fase Diseño

**Files:** Modify `src/Factory.Core/Models/Run.cs` (agregar `Design` al final del enum); Create `src/Factory.Orchestration/PhaseRunners/DesignPhaseRunner.cs`, `src/Factory.CLI/Commands/DesignCommand.cs`; Modify `src/Factory.CLI/Program.cs` (registrar `design` y `IStitchClient`); Test `tests/Factory.Core.Tests/DesignPhaseRunnerTests.cs`.

**Interfaces:**
- Consumes: `IStitchClient` (Task 8), `PromptLibrary` (Task 2), `AuditPanel` (Task 13), `RepoContext.ReadOnly`, `run.Metadata["mode"]` (Task 3).
- Flujo: director (`design/director.md`, con resultados de UI UX Pro Max) → `brief.md` → Stitch → `AuditPanel` con auditores impeccable, taste, ui-ux-pro-max, movimiento (si existe), referencias → si `Graves > 0` y vuelta < 2: rehacer Stitch con los hallazgos graves agregados al brief → guardar `audit.json` (AuditReport) en la fase `design`.
- Test extra: `GraveFindings_ReworkMaxTwoRounds` (auditor falso siempre grave → Stitch se llama 3 veces en total, no más).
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
- [ ] Step 1b: en la tarjeta, línea "Auditoría: N auditores · V vueltas · G graves / M medias / L leves" y lista desplegable de hallazgos (`audit.json`), con los auditores caídos marcados.
- [ ] Step 2: tarjeta "Fase Diseño" como en la maqueta: miniaturas (`<img>` de `/design/files/...`), nombre de cada pantalla, botones **Pedir cambios** (abre textarea + enviar) y **Aprobar diseño**; en modo `manual` muestra el prompt con botón **Copiar prompt para Stitch**.
- [ ] Step 3: `node --check` (`.artifacts/p9k`); Claude prueba con un ticket offline=false sin clave (modo manual) y manda captura.

### Task 12 (p9l): Revisión visual en Review

**Files:** Modify `src/Factory.Review/AdversarialReviewEngine.cs`; Test `tests/Factory.Review.Tests/DesignAuditTests.cs`.

**Interfaces — Produces:** si hay `design/manifest.json` con status `generated` o aprobado, Review corre `AuditPanel` (Task 13) sobre el HTML/CSS construido + las pantallas aprobadas, con los mismos auditores de diseño más `reglas/pagos-auditor.md` cuando `RuleSelector.MentionsPayments(spec)`; el juez usa modelo `claude` si existe `ANTHROPIC_API_KEY`. Gravedad `grave` → severidad `high`, `media` → `medium`, `leve` → `low` en el formato de hallazgos actual.

- [ ] Step 1: tests con fake agent: `NoDesign_NoAudit`; `WithDesign_AddsAuditFindings`; `UsesClaude_WhenKeyPresent` (fake router registra el modelo pedido).
- [ ] Step 2-4: fallan → implementar → verdes (`.artifacts/p9l`).

---

### Task 14 (p9n): Panel cómodo en el celular (sin zoom)

Tomás cambió de idea: quiere usar la factory en el celular sin zoom, sobre todo para **guardar Reels** mientras los mira. **Files:** Modify `src/Factory.Dashboard/wwwroot/index.html`.

- [ ] Step 1: volver el viewport a `width=device-width, initial-scale=1.0`.
- [ ] Step 2: a menos de 768 px: lista y detalle en una columna (el detalle se abre al tocar un ticket, con botón "← Tickets"), fases con scroll horizontal, botones y campos de al menos 44 px, modal "Nuevo ticket" a pantalla completa.
- [ ] Step 3: `node --check` (`.artifacts/p9n`); Claude prueba a 390 px de ancho y manda captura.

### Task 15 (p10a): Bandeja de Reels desde el celular (adelantada de p10)

Guardar links ya, aunque el análisis con Codex (resto de p10) llegue después. **Files:** Create `src/Factory.Dashboard/ReferenceInbox.cs`, `src/Factory.Dashboard/wwwroot/manifest.webmanifest`, `src/Factory.Dashboard/wwwroot/sw.js`, `src/Factory.Dashboard/wwwroot/icon-192.png`, `src/Factory.Dashboard/wwwroot/icon-512.png`, `docs/CELULAR.md`; Modify `src/Factory.Dashboard/Program.cs`, `src/Factory.Dashboard/wwwroot/index.html`; Test `tests/Factory.Integration.Tests/ReferenceInboxTests.cs`.

**Interfaces — Produces:**
- `ReferenceInbox(string dataDir)` guarda en `<data>/referencias/bandeja.json` una lista de `ReferenceItem(string Id, string Url, string? Nota, DateTime GuardadoEn, string Estado)` (`Estado` = `"pendiente"`; p10 lo pasa a `"analizada"`).
- `POST /api/referencias` `{ url, nota? }` → 201 (url obligatoria, `http/https`; si viene texto con un link adentro, se extrae el primer link; duplicado → 200 con el existente). `GET /api/referencias` → lista, más nueva primero. `DELETE /api/referencias/{id}`.
- `GET /compartir?url=&text=&title=` (destino del botón Compartir de Android): extrae el link, guarda y muestra "Guardado ✓" con botón "Ver bandeja".
- `manifest.webmanifest`: `name` "Factory", `display` "standalone", colores `#1a1b1e`, íconos grises, `share_target` `{ "action": "/compartir", "method": "GET", "params": { "url": "url", "text": "text", "title": "title" } }`. `sw.js` mínimo (requisito para instalar la app en Android; sin cache offline).
- Panel: pestaña/sección **Referencias** con caja "Pegá el link del Reel" + nota opcional + lista con fecha y estado.
- `docs/CELULAR.md`: Android = instalar la app desde Chrome y usar Compartir → Factory; iPhone = Atajo de iOS que hace POST a `/api/referencias` con el link compartido (paso a paso).

- [ ] Step 1: tests: `Post_SavesAndLists`; `Post_TextWithLink_ExtractsUrl` ("Mirá esto https://www.instagram.com/reel/abc/?igsh=x" → url que empieza con `https://www.instagram.com/reel/abc`); `Post_Duplicate_Returns200Existing`; `Post_NotAUrl_Returns400`; `Share_GetSavesAndShowsOk`.
- [ ] Step 2-4: fallan → implementar → verdes (`.artifacts/p10a`). Step 5: Claude prueba en el panel y manda captura.

### Task 16 (p9o): Monitor — ver todo desde el celular (pedido de Tomás)

**p9o1 (C#)** — Files: Create `src/Factory.Core/Services/UsageMeter.cs`, `src/Factory.Dashboard/MonitorService.cs`; Modify `src/Factory.Core/Services/ModelRouter.cs`, `src/Factory.Dashboard/Program.cs`; Test `tests/Factory.Core.Tests/UsageMeterTests.cs`, `tests/Factory.Integration.Tests/MonitorTests.cs`.
- `UsageMeter(string dataDir)`: `Record(UsageEntry e)` agrega una línea JSON a `<data>/uso/llamadas.jsonl`; `UsageEntry(DateTime Fecha, string Modelo, int? TokensEntrada, int? TokensSalida, int EstadoHttp, double Segundos, string? Ticket)`. `ModelRouter` registra cada llamada (tokens desde el campo `usage` de la respuesta si viene; si no, null). Nunca guarda prompts ni claves.
- `GET /api/monitor` → `{ tickets: [{id, ticket, titulo, fase, estado, desde, esperandoAprobacion}], uso: { hoy: [{modelo, llamadas, tokensEntrada, tokensSalida, errores429, costoEstimadoUsd}], mes: [...] }, agentes: [{tarea, veredicto, fecha}] (últimos 10 `logs/agents/*.out`, leyendo la línea "VEREDICTO:"), avisos: [{nivel, texto}] }`. Costos con precios por modelo en `<data>/precios-modelos.json` (editable; Nemotron = 0).
- Tests: `Record_AppendsLine`; `Summary_CountsCallsTokensAnd429ByModel`; `Monitor_ReadsAgentVerdicts`; `Monitor_NoData_ReturnsEmptyLists`.

**p9o2 (HTML)** — pestaña **Monitor** (en el celular es la primera pantalla): tarjetas "En curso" (tickets con fase y tiempo; los que esperan aprobación resaltados con botón directo), "Consumo hoy / mes" (por modelo: llamadas, tokens, 429, costo), "Agentes" (últimas tareas con veredicto), "Avisos" (429 repetidos, tickets fallados). Refresca cada 10 s. Paleta gris.

**p9o3 (avisos al celular)** — Web Push con el paquete NuGet `WebPush`: claves VAPID generadas una vez en `<data>/push/`, botón "Activar avisos en este celular" en el panel (guarda la suscripción en `<data>/push/suscripciones.json`), `sw.js` muestra la notificación. Avisa cuando: diseño listo para aprobar, ticket terminado, ticket fallado, 3+ errores 429 en 10 minutos. Tests de la lógica de disparo con un emisor falso. Requiere HTTPS (Tailscale) y, en iPhone, la app instalada en la pantalla de inicio.

## Orden de ejecución

p9a → p9b → p9c → **p9n → p10a → p9o1 → p9o2 → p9o3** → p9d → p9e → p9f → p9g → p9h → **p9m** → p9i → p9j → p9k → p9l → p8m → p8b → p8k. Cada tarea: árbol limpio, prompt en `logs/agents/`, guard, verificación de Claude, commit. Captura al celular en las tareas que cambian el panel.

**Bloqueo conocido:** Stitch real necesita `STITCH_API_KEY` (la crea Tomás en la web de Stitch). Sin clave todo funciona en modo "manual".
