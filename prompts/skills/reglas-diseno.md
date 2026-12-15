# Reglas de Diseño — Factory

**Límite**: ≤ 10.000 caracteres. **Fuente única** para Build, Spec, Review, Diseño.

---

## Antes de diseñar
- Leé el **spec completo** (título, descripción, modo, fichas técnicas).
- Identificá **tipo de producto** (SaaS, e-commerce, dashboard, landing, app, place, etc.) → define page-type/site-kind.
- Obtené **Design System** via UI UX Pro Max (`--design-system`) para el rubro; usá sus tokens, paleta, tipografía, componentes, motion dials.
- **Modo "medida"**: diseño custom completo. **Modo "base"**: plantilla estándar, sin Stitch.
- **Offline/--offline**: salteá Stitch, generá prompt manual.
- **Solo lectura**: artefactos en `<runs>/<runId>/design/`, nunca en `<repo>/design/`.

---

## Tipografía
- Base **16px**, line-height **1.5–1.6** en cuerpo.
- Escala **ratio 1.25** (major third) o **1.333** (perfect fourth); tokens `--text-xs` a `--text-6xl`.
- **Font pairing** curada (74 en UI UX Pro Max) según rubro; variable fonts donde aplique.
- `font-display: swap` o `preload`; sin FOIT/FOUT visible.
- **Longitud de línea** 45–75 chars (ch unit en CSS).
- **Nunca** texto < 12px en cuerpo; headings un nivel a la vez (h1→h2→h3).

---

## Color y contraste
- **Tokens semánticos** (CSS custom properties), **nunca hex crudo** en componentes.
- Paleta del panel (admin/dashboard interno):
  - `--bg-canvas #1a1b1e`, `--bg-surface #222326`, `--bg-elevated #2a2b2f`
  - `--bg-hover #2e3034`, `--bg-active #33353a`
  - `--border-subtle #303236`, `--border-strong #404247`
  - `--text-primary #ececee`, `--text-secondary #b4b6bc`, `--text-muted #9a9ca3`
  - `--accent-blue #55575e`, `--accent-blue-soft rgba(180,182,188,0.14)`, `--accent-blue-border rgba(180,182,188,0.42)`
- **Verde/ámbar/rojo SOLO para estados** (éxito/advertencia/error): `#10b981`, `#f59e0b`, `#ef4444`.
- **Nada azul, morado, violeta, lavender** en diseño propio (terceros conservan su color).
- **Contraste** ≥ 4.5:1 (texto), ≥ 3:1 (UI elements, focus rings).
- **Modo oscuro**: pares accesibles definidos; no solo inversión de claros.

---

## Espaciado y layout
- Sistema **4px base**: `--space-1` (4px) … `--space-12` (48px), `--space-16` (64px), `--space-24` (96px).
- **Contenedor**: `max-width: 1200px` (o 1440px), `margin: 0 auto`, **bordes izq/der iguales**.
- **Una sección por pantalla** en hero; secciones **1–2 pantallas** a 1440×900.
- **Grid/stack coherente**: sin stagger aleatorio, sin tilt, sin overlap accidental.
- **Breakpoints**: 1440, 1024, 820, 768, 390 (mobile-first en CSS).
- **Sin scroll horizontal** en 390px; tap targets ≥ 44×44px, separación ≥ 8px.

---

## Movimiento
- **Hero entra una vez** al cargar (`data-enter` + CSS animation).
- **Hover micro-interacciones**: card linked lift 2px, imagen zoom 1.02–1.03, botón step (translateY -1px) / press (scale 0.98), underline draw.
- **Card loops**: 2.5–4s, **reinician en hover** (no continuous).
- **Reduced motion** (`@media (prefers-reduced-motion: reduce)`): todo descansa, **nada oculto**.
- **Máx 4 contextos WebGL** vivos simultáneos.
- **Nada se mueve por scroll** excepto: dealt moments en su sección, big scene (tech only).
- **Duraciones**: enter 600–800ms, hover 150–200ms, press 50–100ms; easing `cubic-bezier(0.2, 0.6, 0.2, 1)`.
- **>5s animación continua** → botón pause visible.

---

## Terminaciones (resumen propio de `make-interfaces-feel-better` y `design-system` de ECC, MIT)
- **Radios concéntricos**: el radio de adentro = radio de afuera − padding; nunca el mismo radio en caja y contenido.
- **Alineación óptica**: íconos dentro de botones centrados a ojo (triángulo de play corrido 1–2 px), no solo por caja.
- **Sombra o borde, no los dos** en la misma tarjeta; sombras suaves de varias capas en vez de una dura.
- **Texto**: `text-wrap: balance` en títulos y `pretty` en párrafos, para no dejar una palabra sola en la última línea.
- **Transiciones solo de lo que cambia** (`transition: transform, opacity`), nunca `transition: all`.
- **Área táctil** ≥ 44 px aunque el ícono sea chico (padding o pseudo-elemento).
- **Estados completos**: hover, foco, cargando (skeleton), vacío y error en cada componente con datos.
- **Auditoría visual**: colores solo de la paleta, jerarquía clara h1 > h2 > cuerpo, espaciado en la escala de 4 px, componentes iguales se ven iguales.

## Celular (≤ 768px)
- **Una columna**; hero, secciones, footer apilados.
- **Botones full-width** (salvo pairs en fila con gap).
- **Menú hamburguesa full-screen** (slide from right/top).
- **Fases con scroll horizontal** (cards) si hay varias; snap points.
- **Tap targets** ≥ 44×44px **verificados a 320px**.
- **Nada bajo barra fija** (safe-area-inset-bottom en iOS).
- **Modal "Nuevo ticket"** a pantalla completa.
- **Viewport**: `width=device-width, initial-scale=1.0` (sin `user-scalable=no`).

---

## Anti-patrones de IA (PROHIBIDO)
- Fade-in en scroll, parallax en texto, scroll-jacking, random blinking.
- Stock photos pasadas por producto/gente/lugar del cliente (stand-ins listados en reporte, nunca con logo ajeno).
- Logos dibujados imitando reales.
- Reviews, quotes, customers, figures inventados.
- **Violet/lavender** en acento, ground, gradient, effect, tint (terceros: su color).
- Copiar código/copy/pics/efecto signature de sitio referencia (figma.com, x.ai son barra, no plantilla).
- Borrar/editar archivos del kit de skills para pasar checks.
- **Tailwind vía CDN** — CSS propio con variables.
- Hex crudo en componentes — tokens semánticos.
- Caption/descripción bajo imágenes — créditos en una línea footer.
- Placeholder/sample note/.example impreso en producción.

---

## Lista de auditoría (ítems verificables, uno por línea)
- [ ] Contraste texto ≥ 4.5:1 en todos los tamaños y estados
- [ ] Contraste elementos UI (bordes, focus rings) ≥ 3:1
- [ ] Touch targets ≥ 44×44px con separación ≥ 8px (verificar a 390px y 320px)
- [ ] Focus rings visibles y no ocultos (outline/ring + offset)
- [ ] Alt text en imágenes de contenido; alt="" solo en decorativas
- [ ] Jerarquía headings correcta (h1→h2→h3 sin saltos)
- [ ] Lang declarado (`<html lang="es">`)
- [ ] Meta viewport correcto (`width=device-width, initial-scale=1.0`)
- [ ] Base font-size 16px, line-height 1.5–1.6
- [ ] Escala tipográfica ratio consistente (1.25 o 1.333)
- [ ] Tokens semánticos usados (no hex crudo en componentes)
- [ ] Paleta del panel respetada (si admin/dashboard) o Design System del rubro
- [ ] Verde/ámbar/rojo solo para estados; sin azul/morado/violeta propio
- [ ] Espaciado múltiplo de 4px (--space-*)
- [ ] Contenedor centrado, bordes izq/der iguales
- [ ] Hero llena primera pantalla sola; botón principal dentro
- [ ] Secciones 1–2 pantallas a 1440×900; una sección por pantalla
- [ ] Sin scroll horizontal en 390px
- [ ] Hero entrance una vez (data-enter)
- [ ] Hover: card lift 2px, img zoom 1.02–1.03, btn step/press
- [ ] Card loops 2.5–4s, reinician en hover
- [ ] Reduced motion: todo descansa, nada oculto
- [ ] Máx 4 contextos WebGL vivos
- [ ] Nada animado por scroll salvo dealt moments/big scene (tech)
- [ ] Mobile: una columna, botones full-width, menu full-screen
- [ ] Tap targets 44×44px a 320px; nada bajo barra fija
- [ ] Sin fade-in scroll, parallax, scroll-jacking, blink aleatorio
- [ ] Sin stock photos como propias; stand-ins documentados
- [ ] Sin logos dibujados imitando reales
- [ ] Sin copy inventado (reviews, quotes, cifras)
- [ ] Sin violet/lavender en diseño propio
- [ ] Sin Tailwind CDN; CSS propio con variables
- [ ] Créditos fotos en una línea footer; sin captions bajo imágenes
- [ ] Sin placeholders/.example en producción
- [ ] Form labels visibles, errors bajo su campo, submit funcional
- [ ] Links aterrizoan; no 404 internos
- [ ] Performance: sin FAIL en perf.mjs (peso imágenes, CLS, contextos)

---

## Stack
- **HTML/CSS/JS plano** — sin frameworks (React, Vue, Svelte, etc.) salvo que el spec lo exija explícitamente.
- **CSS propio con custom properties** (`--token-name`) — tokens de Design System.
- **Sin Tailwind por CDN** — ni en HTML, ni en JS, ni en build.
- **Librerías de UI**: solo elementos de Uiverse (HTML/CSS, MIT) adaptados a los tokens, según `referencias/uiverse.md`. Vengeance UI, Animate UI, Forge UI y UI Lora son solo referencia visual.
- **Archivos chicos** — un CSS por componente/sección si ayuda, o `styles.css` único < 50KB gzipped.
- **Comentarios del por qué** — en CSS: `/* --accent-blue: panel primary button, no azul genérico */`, en HTML: `<!-- hero entrance per taste-skill rule 5 -->`.
- **Imágenes**: WebP/AVIF con fallback; `loading="lazy"` below fold; `width`/`height` explícitos (anti-CLS).
- **Icons**: SVG inline o `<img>`; iconos reales full-color (skill icons.md); nunca emoji.
- **Accessibility first**: todo lo de arriba + ARIA labels donde HTML no alcanza, live regions para toasts, skip link primera en tab order.