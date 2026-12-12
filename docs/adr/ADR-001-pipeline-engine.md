# ADR-001 — Motor de pipeline propio con state machine explícita

- **Estado:** Aceptada (2026-12-12)
- **Decisores:** Responsable de producto y equipo de Seniority Factory
- **Alcance:** Núcleo de orquestación, persistencia y ejecución de agentes
- **Relacionados:** [ARCHITECTURE.md](../../ARCHITECTURE.md), ADR-002 (persistencia), ADR-003 (model router), ADR-004 (review adversarial)

## Contexto

Seniority Factory tiene que automatizar el ciclo completo de una feature —spec, plan, build, review, verify, ship y learn— con agentes especializados, ejecución paralela, revisión adversarial y evidencia verificable. Es una herramienta interna que corre sobre el repo de Enlatado y debe poder demostrarse sin depender de APIs externas.

El equipo trabaja en .NET 11, con Windows como entorno principal, SQLite como almacenamiento local y Git como memoria durable. No hay infraestructura de orquestación distribuida ni un runtime Python propio. La escala inicial es de una feature por vez por workspace, con builds acotados por `execution.maxParallelBuilders` y reviews con fan-out fijo de seis.

Restricciones que condicionan la decisión:

- El CLI debe funcionar con `--offline` para demo y CI, sin claves ni red.
- Cada fase tiene que poder reanudarse después de un corte sin repetir trabajo ya confirmado.
- Los permisos por agente, el costo por llamada y los artefactos producidos deben ser auditables.
- El humano solo decide merge, waivers y políticas; el resto del flujo debe ser autónomo.
- Los proveedores de modelos son heterogéneos: Nemotron por NVIDIA NIM (OpenAI-compatible), Claude por Anthropic y Codex/OpenAI por API compatible.
- No se permiten wrappers de CLI como `opencode run`, `codex exec` o `claude -p`.

La pregunta es qué base usar para orquestar todo eso: un motor propio, wrappers de asistentes existentes, un framework de agentes, un script monolítico o event sourcing.

## Decisión

Adoptamos un **motor de pipeline propio**, con una state machine explícita y fases implementadas como handlers. La decisión incluye ocho puntos acoplados:

1. **State machine explícita.** Las fases de trabajo son `Spec`, `Plan`, `Build`, `Review`, `Verify`, `Ship` y `Learn`; al cerrar, la corrida pasa a `Completed` o `Failed`. La observabilidad es transversal y se consulta con `factory status`. Los estados de corrida son `Pending`, `Running`, `Completed`, `Failed` y `Cancelled`.

```
Pending ──▶ Running ──▶ Completed
                │
                ├──▶ Failed
                └──▶ Cancelled

Spec ──▶ Plan ──▶ Build ──▶ Review ──▶ Verify ──▶ Ship ──▶ Learn ──▶ Completed
                                  │           │
                                  └─ fixer ───┘   (re-verify antes de avanzar)
```

2. **Fases como handlers.** Cada fase implementa un contrato único: recibe la corrida, su contexto aislado y devuelve un `PhaseResult` con éxito, artefacto, error y duración. El handler no conoce el CLI ni decide el orden; el `PipelineEngine` valida el gate y persiste la transición.
3. **SQLite + Git como fuente de verdad.** `SqliteFactoryStore` guarda estado operativo, intentos y findings en `data/factory.db`. Los artefactos completos viven en `docs/factory/<feature-id>/` y se versionan en Git. La DB es índice y registro de auditoría; Git es la evidencia durable.
4. **APIs HTTP directas.** Los agentes hablan con APIs OpenAI-compatible y Anthropic mediante clientes propios. `ModelRouter` resuelve modelo, timeout y reintentos por rol. No hay procesos hijos que actúen como agentes.
5. **Artefactos versionados y estables.** `spec.md`, `criteria.json`, `review.json`, `test-results.json`, `learning.json` y el resto de los contratos tienen nombres fijos por feature, para que la reanudación y la revisión humana sean simples.
6. **Offline-first.** `--offline` usa plantillas y fixtures deterministas en todas las fases que lo soportan. El mismo camino de código se ejercita en demo y CI, sin ramas paralelas de mentira.
7. **Aislamiento por subtarea.** Cada agente recibe solo el sobre que le corresponde. Los reviewers no ven findings de pares; los skeptics juzgan evidencia, no identidades. El fan-out se limita y se mide.
8. **Gates duros.** `Review` no avanza con blockers confirmados; `Verify` no avanza con gaps sin waiver humano; `Ship` no publica nada sin review y verify completos. El merge lo decide una persona.

Invariantes que el motor debe sostener:

- Una sola corrida activa por `feature_id`, protegida por lock.
- Una fase solo avanza si su artefacto existe, tiene hash registrado y su gate se cumple.
- Toda transición se escribe en una transacción; si el proceso muere, se reanuda desde la última fase completa.
- Los handlers son idempotentes: re-ejecutar la misma fase no duplica la feature ni corrompe el estado.
- Cada llamada a un modelo registra modelo, tokens, duración y resultado en metadatos.
- Los prompts y la configuración efectiva quedan identificados por hash en la corrida.

## Alternativas consideradas

### A. Wrappers de CLI (`opencode run`, `codex exec`, `claude -p`)

La opción más rápida para arrancar: se invoca un asistente ya construido y se le pasa el prompt. La descartamos por razones estructurales, no por preferencia estética.

- **Permisos opacos.** El wrapper trae su propio modelo de herramientas y aprobaciones; no se puede imponer la allowlist de archivos, comandos y red de Factory sin depender de flags del hijo.
- **Shell injection y quoting.** Pasar prompts, diffs y rutas por línea de comandos abre la puerta a inyección; los prompts largos y el contenido del ticket son datos no confiables.
- **Salida frágil.** Parsear texto libre para obtener findings, tokens o errores es inestable; los exit codes no distinguen "falló el modelo" de "falló la herramienta" o "el agente se negó".
- **Secretos y autenticación anidados.** La clave viaja al proceso hijo y su ciclo de vida queda fuera del control de Factory.
- **Costo y observabilidad incompletos.** No hay garantía de obtener tokens, modelo efectivo y duración por llamada.
- **Offline imposible o dependiente de instalación.** El binario del asistente y su configuración pasan a ser parte de la cadena crítica.
- **Doble debugging.** Cuando algo falla hay que depurar Factory, el wrapper y el modelo; la causa raíz se vuelve difusa.
- **Version drift.** Un update del CLI cambia comportamiento sin que cambie el repo.

La decisión del usuario fue explícita: clientes HTTP directos, sin wrappers. Esta ADR la fundamenta y la vuelve política.

### B. Framework de agentes (LangGraph, CrewAI u similares)

Un framework de grafos o crews resuelve checkpoints, routing y composición de agentes. Lo descartamos para Sprint 0:

- **Runtime ajeno.** LangGraph y CrewAI son Python; sumar un segundo runtime a un equipo .NET aumenta despliegue, debugging y superficie de dependencias.
- **Estado escondido.** El checkpoint y el formato de memoria del framework no son el contrato de artefactos que necesitamos auditar; migrar después sería caro.
- **Abstracción que no cubre el dominio.** El framework orquesta agentes, pero no sabe de criterios ejecutables, AFIP, severidad de findings, worklist ni gates de merge. Igual habría que construir la mitad del sistema.
- **Prompts y contexto menos controlables.** Necesitamos overrides por fase, hashes y aislamiento estricto; los defaults del framework juegan en contra.
- **Lock-in y churn.** La API cambia rápido y el comportamiento del equipo queda atado a la versión del framework.
- **Sobredimensionado.** Para una state machine lineal con siete fases y fan-out acotado, el framework agrega más magia que ayuda.

No descartamos usar una librería para grafos o scheduling si un caso futuro lo justifica. Lo que no delegamos es el contrato de fases, la persistencia y los gates.

### C. Monolito o script único

Un único programa que hace todo de punta a punta es tentador para la demo. Lo descartamos porque impide testear fases por separado, reanudar sin repetir, aislar contexto y auditar transiciones. También vuelve imposible el fan-out controlado y mezcla responsabilidades que el producto quiere separar. La modularidad granular es una regla, no una preferencia.

### D. Event sourcing

Un log de eventos inmutable da auditoría fuerte y reconstrucción de estado. Para Sprint 0 es sobredimensionado: exige diseñar eventos, versionarlos, mantener proyecciones y lidiar con consistencia eventual. Además, el equipo necesita hoy una state machine simple y un índice consultable, no un sistema distribuido. La combinación `phases` + `artifacts` + historial Git ya da trazabilidad suficiente. Revisaremos event sourcing si aparecen múltiples nodos, replay o colaboración concurrente real.

## Consecuencias

### Positivas

- Control end-to-end de permisos, contexto, costos y formato de salida.
- Reanudación por fase e idempotencia verificable con tests.
- Demo y CI deterministas con `--offline`, sin claves ni red.
- Artefactos legibles y versionados que sobreviven a la herramienta.
- Fases testeables de forma aislada y reemplazables sin tocar el resto.
- Auditoría conjunta en SQLite y Git, sin depender de un servicio externo.
- El modelo de datos y los gates quedan en el repo, no en la cabeza de un framework.
- Es posible cambiar de proveedor de modelos sin reescribir el pipeline.

### Negativas

- Hay que mantener el motor: state machine, migraciones, locking y recuperación.
- Más código propio que apoyarse en un framework, especialmente al principio.
- La observabilidad y el dashboard hay que construirlos; Sprint 0 solo tiene logs y `status`.
- SQLite tiene un solo escritor; si crece la concurrencia habrá que evaluar PostgreSQL.
- Los clientes HTTP de cada proveedor requieren mantenimiento ante cambios de API.
- La disciplina de handlers idempotentes no es opcional: un handler mal escrito rompe la reanudación.

## Riesgos y mitigaciones

| Riesgo | Mitigación |
|---|---|
| Deriva entre estado de la DB y artefactos | Validar existencia y hash antes de avanzar; tests de reanudación con corte simulado |
| Dos procesos sobre la misma feature | Lock por `feature_id`, WAL y transacciones cortas |
| Handler no idempotente | Contrato único, tests por fase, escritura atómica de artefactos |
| Costo descontrolado por fan-out | Límite de paralelismo, contexto acotado, registro de tokens; presupuesto automático en Sprint 1 |
| Cambio de comportamiento por prompt o modelo | Hash de prompts y configuración en la corrida; fixtures de regresión |
| Divergencia entre offline y online | Los fixtures son contract tests; el mismo pipeline ejecuta ambos modos |
| Complejidad del motor | Fases chicas, interfaces en `Factory.Core`, ADR para cambios estructurales |
| Reintroducir wrappers por conveniencia | Prohibición explícita; cualquier excepción requiere una nueva ADR |

## Métricas de éxito

- **Reanudación:** el 100% de las fases se recupera desde la última fase completa tras matar el proceso, sin duplicar artefactos.
- **Determinismo offline:** dos corridas de `factory demo --reset` producen los mismos artefactos normalizados en todas las fases soportadas.
- **Gate:** 0 merges con blockers confirmados o criterios fallidos sin waiver registrado durante el piloto.
- **Auditoría:** 100% de las transiciones tienen fase, timestamp, resultado y artefacto asociado; 0 ediciones manuales de la DB.
- **Costo:** 100% de las llamadas registran modelo y tokens; el costo por feature es visible en `status` o metadatos.
- **Calidad:** reducción medible de findings duplicados después del dedup y de reincidencias después de Learn.
- **Velocidad:** la demo offline completa corre en menos de 60 segundos en una máquina de desarrollo estándar.
- **Mantenimiento:** un cambio de fase no requiere tocar el CLI ni más de un proyecto, salvo su handler y sus tests.

## Referencias

- [ARCHITECTURE.md](../../ARCHITECTURE.md) — pipeline, componentes, artefactos y estado de Sprint 0.
- `src/Factory.Orchestration` — `PipelineEngine`, fase runners y `SqliteFactoryStore`.
- `src/Factory.Core` — dominio, `IFactoryStore`, `IProcessRunner`, `IClock`.
- `src/Factory.Agents` — `ModelRouter`, clientes HTTP y `PromptLoader`.
- `policies/agent_permissions.rego`, `policies/review_severity.rego`, `policies/merge_gates.rego`.
- `docs/factory/feat-001-pipeline-engine/` — dogfooding del motor.
- ADR-002 (persistencia SQLite + Git), ADR-003 (model router), ADR-004 (review adversarial), propuestas.
