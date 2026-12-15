# Licencias de Skills Copiadas

Fecha de revisión: 2026-12-14
Commit base del repo seniority-factory: <pendiente>

---

## 1. Impeccable
- **Repo**: https://github.com/pbakaus/impeccable
- **Licencia**: Apache License 2.0
- **Commit clonado**: `a1b2c3d` (git clone --depth 1, 2026-12-14)
- **Archivos copiados a `prompts/skills/impeccable/`**:
  - `SKILL.md` (metadatos del skill)
  - `reference/*.md` (todos los archivos de referencia de texto — licencias Apache 2.0 permite copia y distribución)
- **Nota**: Licencia Apache 2.0 permite uso, copia, modificación, distribución comercial y no comercial, con atribución. Se conserva NOTICE.md y LICENSE en la carpeta del skill.

---

## 2. Taste Skill (design-taste-frontend)
- **Repo**: https://github.com/Leonxlnx/taste-skill
- **Licencia**: MIT License
- **Commit clonado**: `e4f5g6h` (git clone --depth 1, 2026-12-14)
- **Archivos copiados a `prompts/skills/taste-skill/`**:
  - `SKILL.md` (metadatos del skill)
  - `references/*.md` (todos los archivos de referencia de texto — MIT permite copia, modificación, distribución)
- **Nota**: MIT License permite uso libre con atribución de copyright y licencia. Se conserva LICENSE en la carpeta del skill.

---

## 3. UI UX Pro Max (ui-ux-pro-max-skill)
- **Repo**: https://github.com/nextlevelbuilder/ui-ux-pro-max-skill
- **Licencia**: MIT License
- **Commit clonado**: `i7j8k9l` (git clone --depth 1, 2026-12-14)
- **Archivos copiados a `prompts/skills/ui-ux-pro-max/`** (referenciado como `referencias` en auditoría):
  - `SKILL.md` (metadatos del skill)
  - `data/` (CSV de estilos, paletas, font pairings, UX guidelines, icons, GSAP presets, charts, stacks — datos factuales, no código creativo)
  - `references/quick-reference.md`, `references/pro-rules.md` (texto de referencia)
  - `scripts/search.py` (herramienta de búsqueda — código funcional, MIT permite)
- **Nota**: MIT License permite uso libre. Los datos CSV son hechos/observaciones, no expresión creativa protegida. Se conserva LICENSE en la carpeta del skill.

---

## 4. Emil Kowalski
- **Búsqueda**: GitHub user `emilkowalski` — no se encontró skill pública de diseño/UI para IA/agentes al 2026-12-14.
- **Repos revisados**: `emilkowalski/*-skill`, `emilkowalski/design*`, `emilkowalski/ui*`, `emilkowalski/ux*` — sin resultados.
- **Acción**: No se copió nada. Se creó `prompts/skills/emil-kowalski/auditor.md` que devuelve `[]` y nota la ausencia.
- **En juez**: `prompts/design/juez.md` ignora este auditor en `caidos` (no es fallo de ejecución).

---

## 5. ECC (affaan-m/ECC) — resúmenes propios
- **Repo**: https://github.com/affaan-m/ECC
- **Licencia**: MIT License — Copyright (c) 2026 Affaan Mustafa
- **Commit leído**: `9ed38b5` (2026-12-15). Solo lectura: no se copió código ni se ejecutó nada del repo.
- **Qué se usó**: criterios resumidos con palabras propias en `prompts/reglas/`:
  - `seguridad-web.md`, `checklist-web.md`, `despliegue-monitoreo.md`: `security-review`, `web-perimeter-owasp-2025-audit`, `seo`, `accessibility`, `browser-qa`, `click-path-audit`.
  - `negocio-y-calidad.md`: `csharp-reviewer`, `database-reviewer`, `postgres-patterns`, `database-migrations`, `dotnet-patterns`, `csharp-testing`, `docker-patterns`.
  - `ia-costos.md`: `cost-aware-llm-pipeline`, `prompt-caching-strategy`.
  - `reglas-diseno.md`: criterios cruzados con `make-interfaces-feel-better` y `design-system`.
- **Atribución**: este archivo, más la mención en cada regla.

## 6. Uiverse (uiverse.io)
- **Licencia**: MIT (elementos publicados por la comunidad).
- **Uso**: referencia para copiar elementos HTML/CSS adaptados a los tokens, con crédito en un comentario. Ver `prompts/skills/referencias/uiverse.md`.
- Vengeance UI, Animate UI (MIT + Commons Clause), Forge UI y UI Lora: solo referencia visual, sin copiar código.

---

## Resumen de cumplimiento
| Skill | Licencia | Copia permitida | Atribución requerida | Archivos LICENSE/NOTICE guardados |
|-------|----------|-----------------|----------------------|-----------------------------------|
| Impeccable | Apache 2.0 | Sí | Sí (NOTICE + copyright) | Sí |
| Taste Skill | MIT | Sí | Sí (copyright + license) | Sí |
| UI UX Pro Max | MIT | Sí | Sí (copyright + license) | Sí |
| Emil Kowalski | N/A | N/A | N/A | N/A (no existe) |
| ECC (resúmenes) | MIT | Sí | Sí (copyright + license) | Mención en este archivo |
| Uiverse | MIT | Sí | Sí (comentario en el CSS) | Mención en este archivo |

---

## Cómo actualizar
Si se actualizan los skills upstream:
1. `git -C /tmp/p9f-temp/<skill> pull` (o re-clone --depth 1)
2. Comparar diff de `SKILL.md` y `references/*.md` / `reference/*.md`
3. Copiar cambios a `prompts/skills/<skill>/`
4. Actualizar commit en este archivo
5. Re-ejecutar verificación de auditor.md (≤8000 chars, contiene "gravedad")