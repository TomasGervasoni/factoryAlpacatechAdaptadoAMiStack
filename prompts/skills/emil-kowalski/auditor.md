# Auditor: Emil Kowalski (Skill no encontrada)

## Estado
**No se encontró skill pública de Emil Kowalski (usuario `emilkowalski` en GitHub) al 2026-12-14.**
- Búsqueda en GitHub: no hay repo `emilkowalski/*-skill`, `emilkowalski/design-skill`, `emilkowalski/ui-skill` ni similar.
- Perfil `emilkowalski` existe pero no publica skills de diseño para IA/agentes.
- Ver `prompts/skills/LICENCIAS.md` para detalle.

## Comportamiento del auditor
Como la skill no existe, este auditor **siempre devuelve array vacío** `[]` y no emite hallazgos.

```json
[]
```

## Nota para el juez
El juez (`prompts/design/juez.md`) debe ignorar este auditor en el conteo de auditores caídos (`CaidosAuditors`) ya que no es un fallo de ejecución sino ausencia intencional de skill.

## Campo gravedad
Aunque no emite hallazgos, el formato de salida usa el campo `gravedad` (grave|media|leve) según especificación común de auditores.

Formato de hallazgo (no se emite ninguno): `{ "gravedad": "grave|media|leve", "regla", "evidencia", "arreglo" }`.
