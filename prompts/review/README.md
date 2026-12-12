# Prompts de review
Este directorio contiene los prompts del pipeline de review de la Factory. Seis reviewers independientes analizan el mismo diff con lentes distintos; después tres skeptics cross-model auditan cada finding. La salida es JSON estricto y alimenta `review.json` y `worklist.json`.
Los prompts son agnósticos al transporte: el orquestador los envía por HTTP API y parsea la respuesta. No dependen de un transporte específico ni de estado de conversación.
## Archivos
| Archivo | Rol | Modelo típico |
| --- | --- | --- |
| `architecture.md` | Coherencia con ADRs, límites, contratos, multi-tenant y migraciones | Nemotron |
| `correctness.md` | Bugs, edge cases, async, transacciones, idempotencia y contratos | Nemotron |
| `security.md` | AuthN/AuthZ, IDOR, injection, secretos, JWT, RLS, AFIP y uploads | Nemotron |
| `performance.md` | N+1, índices, allocations, pooling, payloads y renders | Nemotron |
| `reuse.md` | Duplicación de reglas, helpers existentes y contratos repetidos | Nemotron |
| `tests.md` | Gaps de cobertura mapeados a ACs, tests frágiles y mocks | Nemotron |
| `skeptic-nemotron.md` | Escepticismo adversarial: lógica, edge cases, spec y costo/beneficio | Nemotron |
| `skeptic-claude.md` | Lead adjudicator: evidencia línea por línea y tie-break final | Claude |
| `skeptic-codex.md` | Implementación: compila, rompe contratos, cubre el caso | Codex/OpenAI |

Los reviewers corren en paralelo con contexto aislado. No ven los findings de los otros: la diversidad de lentes es intencional.
## Los seis reviewers

- **Architecture** valida el diff contra ADRs aceptadas, límites de módulos, dirección de dependencias, contratos públicos, aislamiento multi-tenant y estrategia de migraciones. Una violación debe citar el ADR y la línea exacta; el estilo cosmético queda afuera.
- **Correctness** exige un escenario de falla concreto: input o evento, resultado esperado y resultado real. Distingue bug de preferencia y cubre nulls, async/await, carreras, transacciones, idempotencia, estados imposibles y contratos API/DB.
- **Security** razona como atacante con evidencia: fuente, sink, control faltante e impacto. Cubre OWASP Top 10, BOLA/IDOR, SQLi, XSS, CSRF, SSRF, secretos, JWT y refresh rotation, RLS, certificados AFIP, uploads y logs con PII.
- **Performance** solo reporta con hot path y volumen o costo demostrable. Prioriza N+1, queries sin índice, lecturas sin límite, sync-over-async, pooling, payloads, streaming y re-renders de React Native; rechaza micro-optimizaciones especulativas.
- **Reuse** busca reglas de negocio duplicadas, validaciones copiadas, contratos repetidos y helpers existentes ignorados. Exige dos usos concretos o un helper más la copia nueva; no pide abstracción prematura.
- **Tests** mapea cada gap a un AC o escenario, revisa que las aserciones puedan fallar y detecta mocks que ocultan SQL, tenant, serialización o AFIP. No persigue porcentajes de cobertura.

Cada reviewer devuelve como máximo 12 findings, prioriza señal sobre volumen y no inventa archivos ni líneas. Si no hay hallazgos, devuelve `findings: []`.
## Los tres skeptics

- **Nemotron** ataca el razonamiento del reviewer: reconstruye la cadena causal, busca guards y constraints, verifica consistencia con la spec y cuestiona la relación costo/beneficio. Su sesgo es escéptico, no destructivo.
- **Claude** es el lead adjudicator y tie-breaker. Reconstruye cada finding, chequea la evidencia línea por línea, detecta duplicados y severity inflation, y emite el veredicto final cuando Nemotron y Codex discrepan. Su veredicto desempata.
- **Codex** evalúa implementación y correctness con mentalidad de compiler/test: ¿el bug es alcanzable?, ¿el fix compila con nullable y warnings as errors?, ¿rompe contratos?, ¿necesita migración? Detecta findings no accionables en .NET, TypeScript y PostgreSQL.

Los skeptics no confían en el reviewer: verifican en el diff. `confirmed` requiere evidencia directa; `rejected` cubre falsos positivos, duplicados y código ya resuelto; `disputed` cubre contexto faltante o impacto debatible. No agregan findings nuevos, salvo un Blocker de seguridad en `notes`.
## Flujo

1. **Fan-out**: se ejecutan los seis reviewers en paralelo, cada uno con el diff, la spec, los ADRs y su checklist. El contexto está aislado por reviewer.
2. **Dedup**: se normalizan ruta y línea, se agrupa por causa raíz y se asignan IDs estables (`finding-001`, `finding-002`, ...). Los duplicados se conservan como referencia para los skeptics.
3. **Adversarial**: los tres skeptics juzgan cada finding contra el diff. Claude resuelve desacuerdos y fija la severidad final; su veredicto es autoritativo.
4. **Severity**: se consolida el veredicto y se calibra la severidad. Un Blocker confirmado requiere impacto real y alcanzable; un `disputed` no se promueve silenciosamente.
5. **Worklist**: los findings confirmados se priorizan. Por defecto, Blocker → P0, Concern → P1/P2 y Nit → P3; la política puede ajustarse sin cambiar el contrato de los prompts.

El resultado se escribe en `review.json` con findings, resumen, veredictos y worklist. Los prompts no escriben archivos ni conocen esa persistencia.
## Contrato JSON

Reviewer (idéntico en los seis; cambia solo el valor de `reviewer` y `category`):
```json
{
  "reviewer": "architecture|correctness|security|performance|reuse|tests",
  "findings": [{
    "file": "ruta/relativa/al/repo.ext", "line": 42,
    "severity": "Blocker|Concern|Nit", "category": "Architecture|Correctness|Security|Performance|Reuse|Tests",
    "title": "frase corta y específica",
    "evidence": "qué línea o estructura lo demuestra y por qué es un problema",
    "suggested_fix": "acción concreta y acotada",
    "confidence": 0.0
  }],
  "notes": "opcional, max 2 frases"
}
```
Skeptic:
```json
{
  "skeptic": "nemotron|claude|codex",
  "verdicts": [{
    "finding_id": "finding-001",
    "verdict": "confirmed|rejected|disputed",
    "severity": "Blocker|Concern|Nit",
    "reason": "evidencia concreta del diff",
    "confidence": 0.0
  }],
  "overall_confidence": 0.0,
  "notes": "opcional"
}
```

Reglas de parseo: la respuesta debe ser un único objeto JSON, sin fences ni texto adicional. `line` es un entero positivo en la versión nueva del archivo. `confidence` y `overall_confidence` van de 0.0 a 1.0. Los reviewers no emiten IDs ni veredictos: el dedup los agrega. Un JSON inválido debe fallar el run, no repararse con heurísticas.
## Placeholders

| Placeholder | Contenido |
| --- | --- |
| `{{FEATURE_ID}}` | Identificador de la feature |
| `{{SPEC}}` | Especificación funcional y constraints |
| `{{PLAN}}` | Plan de implementación aprobado |
| `{{ADRS}}` | ADRs aceptadas, con ID, estado y consecuencias |
| `{{DIFF}}` | Diff unificado bajo review |
| `{{FILE_CONTEXT}}` | Archivos completos o parciales alrededor de las líneas cambiadas |
| `{{UNIFIED_FINDINGS}}` | Findings deduplicados con IDs y, si existen, veredictos previos |
| `{{REVIEWER_FINDINGS}}` | Findings de un reviewer, para consolidación o trazabilidad |
| `{{REPO_CONVENTIONS}}` | Layout, naming, patrones y helpers del repo |
| `{{CRITERIA}}` | Criterios de aceptación con ID, tipo, script y timeout |

Solo se sustituyen los placeholders soportados. Si falta un bloque, el prompt debe reportarlo como Concern y no adivinar.
## Versionado

Los prompts se versionan con git y con el hash del archivo registrado en el artefacto del run. La línea base es `review-prompts-v1.0.0`; un cambio de wording que no altera comportamiento es patch, un checklist o filtro nuevo es minor, y un cambio de schema, placeholder o contrato es major.

Todo cambio debe pasar por el mismo PR que actualiza este README si afecta placeholders o contrato. Los runs históricos deben poder reproducirse con el commit y el hash registrados. No se edita un prompt en caliente durante un run.
## Probar un prompt

El comando base es `factory review --offline`: usa fixtures locales, no llama a los proveedores y permite iterar sin costo.

1. Prepará un fixture con un diff conocido y sus archivos de contexto; incluí un caso con finding esperado y un caso limpio.
2. Ejecutá `factory review --offline` apuntando al fixture y al prompt bajo prueba.
3. Validá que la salida parsee como JSON estricto y cumpla el schema: claves exactas, enums válidos, `line` positiva, `confidence` en rango.
4. Verificá que cada `file` y `line` existan en el diff y que la evidencia describa esa línea, no una inventada.
5. Compará contra el golden del fixture: no exijas texto idéntico, pero sí los findings, categorías y severidades esperadas.
6. Probá un diff vacío o sin hallazgos para confirmar `findings: []`, y un contexto incompleto para confirmar el Concern.
7. Repetí con los seis reviewers y con los tres skeptics antes de cambiar el contrato o un placeholder.
## Reglas para cambiar prompts

- Versioná el cambio y registrá el motivo en el commit; no reemplaces un prompt sin trazabilidad.
- No cambies nombres de claves, enums, placeholders ni el schema de reviewer sin migrar el parser y los fixtures.
- Mantené el contrato idéntico en los seis reviewers; las diferencias van en rol, checklist y filtros, no en el JSON.
- Corré `factory review --offline` contra el set de fixtures históricos y revisá falsos positivos y negativos.
- No agregues findings nuevos en los skeptics; solo el Blocker de seguridad permitido en `notes`.
- No incluyas secretos, datos personales ni identificadores de clientes en ejemplos, fixtures o prompts.
- Mantené cada prompt entre 70 y 130 líneas, sin fences Markdown en los prompts de sistema.
- Si el cambio altera severidad o política de worklist, actualizá este README y avisá a los owners del pipeline.
- Si un prompt nuevo empeora la señal, revertí el commit: el pipeline prioriza precisión sobre novedad.
