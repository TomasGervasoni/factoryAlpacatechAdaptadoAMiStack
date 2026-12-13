# Tareas que deja la oficina de agentes (2026-12-13)

Este PR solo **agrega archivos nuevos** (no toca código C#), para no chocar con el trabajo en curso de p9. Las tareas de abajo las reparte el orquestador como siempre: tareas chicas, archivos exactos, bajo guard.

## Archivos nuevos
| Archivo | Qué es |
| --- | --- |
| `prompts/reglas/checklist-web.md` | Pendientes web de Tomás (favicon, OG, responsive, LCP ≤ 2,5 s, WebP/AVIF, 404 propia, HTTPS, meta, sitemap, robots, SEO) como reglas para Spec/Build/Review/Verify |
| `prompts/reglas/seguridad-web.md` | Reglas de seguridad para .NET + HTML/CSS/JS (resumen propio de skills de ECC y de la oficina) |
| `prompts/reglas/despliegue-monitoreo.md` | Umbrales de monitoreo para p12 (resumen de `canary-watch` / `production-audit` de ECC) |
| `scripts/verificar-web.mjs` | Verificador ejecutable del checklist web. Node 20+, sin dependencias. `--lcp` usa Lighthouse con npx |

Los tres `prompts/reglas/*.md` están pensados con el mismo tope que `reglas-diseno.md` (~2.500 tokens cada uno).

## Tareas para conectar (en orden)
1. **Cargar las reglas en los prompts** (Factory.Agents / donde se arme el prompt de cada fase):
   - `checklist-web.md` → Spec, Build, Review y Verify, solo si el ticket tiene pantallas públicas.
   - `seguridad-web.md` → Build y Review, siempre.
   - `despliegue-monitoreo.md` → Ship y el monitor de p12.
   Criterio de listo: test que arma el prompt de Build para un ticket con pantallas y verifica que contiene el título de cada regla.
2. **Verify ejecuta el checklist**: para tickets con pantallas, agregar el criterio `node scripts/verificar-web.mjs <url-local> --lcp` con timeout de 180 s. Si no hay Chrome, correr sin `--lcp` y marcar el LCP como gap.
   Criterio de listo: test de VerifyPhaseRunner con un servidor estático de prueba que falla por falta de favicon.
3. **Auditor de seguridad del equipo de diseño (p9)**: que el "auditor de pagos seguros" use también `seguridad-web.md` y sume la pregunta de webhooks con formato real del proveedor.

## Hallazgos de seguridad en el panel (Factory.Dashboard)
1. ✅ **Arreglado en este PR** (filtro de hosts; probado: `Host: evil.com` → 400, `127.0.0.1` → 200). Falta el token. **Grave: el panel acepta pedidos de cualquier página web (DNS rebinding).** Escucha en `127.0.0.1:5080` sin autenticación y `POST /api/tickets` acepta `Repo` (cualquier carpeta) y `AllowWrites`. Una página maliciosa abierta en el navegador puede apuntar su dominio a 127.0.0.1 y crear tickets que escriben en tu disco. Arreglo chico: limitar los hosts aceptados a `127.0.0.1:5080` y `localhost:5080` (por ejemplo `builder.Configuration["AllowedHosts"] = "127.0.0.1;localhost";` antes de `Build()`, que activa el filtro de hosts de ASP.NET Core), y además pedir un token que el panel genera al arrancar y guarda en `data/`. Test: un request con `Host: evil.com` recibe 400.
2. **Media: el panel usa `AllowAllPolicyEngine`.** Las políticas de `policies/*.rego` (permisos de agentes, gates de merge) no se aplican cuando se corre desde el panel, solo desde la CLI con OPA. Arreglo: usar el mismo motor de políticas que la CLI; si OPA no está instalado, que el panel lo diga en pantalla en vez de permitir todo en silencio.
3. **Leve: `Repo` sin lista permitida.** Limitar `Repo` a carpetas dentro de una lista configurada (por ejemplo `data/proyectos-permitidos.json`).
