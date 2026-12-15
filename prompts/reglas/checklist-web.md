# Reglas: checklist web del cliente

Se suman a Spec, Build, Review y Verify en todo ticket que tenga pantallas públicas (tienda, landing, catálogo).
Ningún sitio de cliente pasa a Ship si falla un punto obligatorio. Fuente: lista de pendientes de Tomás + skill `seo` de ECC (MIT).

## Obligatorios
1. **Favicon**: `favicon.ico` 32×32, `apple-touch-icon` 180×180 y `<link rel="icon">` en todas las páginas.
2. **Imagen Open Graph**: 1200×630 con logo y propuesta del cliente; `og:title`, `og:description`, `og:image`, `og:url`. Imagen accesible (200).
3. **Diseño responsive**: `<meta name="viewport" content="width=device-width, initial-scale=1">`; móvil primero; sin scroll horizontal en 360 px; probado en 360, 768 y 1280 px.
4. **LCP ≤ 2,5 s en móvil** (Lighthouse, perfil móvil). También CLS < 0,1 e INP < 200 ms. Cómo: imagen principal en AVIF/WebP con `fetchpriority="high"` y sin `loading="lazy"`; el resto de las imágenes con `loading="lazy"`, `width` y `height`; fuentes con `font-display: swap` y precarga de la principal; CSS crítico chico; JS con `defer`.
5. **Fotos en WebP o AVIF**: `<picture>` con `<source type="image/avif">`, `<source type="image/webp">` y fallback. Nada de JPG/PNG de más de 100 KB servidos directo.
6. **Página 404 propia**: con la marca y los colores del cliente, buscador o links a categorías y a inicio; el servidor responde **HTTP 404 real** (no 200).
7. **HTTPS**: todo el sitio por HTTPS, redirección 301 de http a https, HSTS, sin contenido mixto.
8. **Meta title y meta description** únicos por página: title 30–60 caracteres con la palabra clave al principio; description 70–155 caracteres, honesta, con llamada a la acción.
9. **sitemap.xml** generado en el build con todas las URLs públicas (no carrito, checkout ni admin). En la entrega queda la tarea manual: **cargarlo en Google Search Console**.
10. **robots.txt**: permite lo público, bloquea `/admin`, `/carrito`, `/checkout`, `/api`; incluye `Sitemap: https://.../sitemap.xml`.
11. **SEO on-page**: un solo `<h1>` por página; `h2`/`h3` según el contenido; `lang="es-AR"`; `<link rel="canonical">` propio; `alt` descriptivo en toda imagen; URLs legibles (`/productos/zapatilla-runner-negra`); enlaces internos entre categorías y productos.
12. **Datos estructurados JSON-LD**: `Organization` o `LocalBusiness` (con dirección y horario si tiene local) en inicio; `Product` + `Offer` (precio, moneda ARS, stock) en cada producto; `BreadcrumbList` en páginas internas.

## Recomendados
- Palabras clave del rubro + zona del cliente ("ferretería en Córdoba") en title, h1 y primer párrafo.
- Perfil de Google Business del cliente (gratis) enlazado desde el sitio.
- `hreflang` solo si hay más de un idioma.

## Cómo se verifica (Verify)
Criterio ejecutable, con el sitio levantado:
```bash
node scripts/verificar-web.mjs http://127.0.0.1:<puerto> --lcp
```
Sale con código 1 si falla un obligatorio. Sin Chrome, correr sin `--lcp` y dejar el LCP como gap a medir a mano.

## Formato de hallazgo (Review)
`{ "gravedad": "grave|media|leve", "regla": "checklist-web/<número>", "evidencia": "archivo:línea o URL", "arreglo": "..." }`
Obligatorios que fallan = grave. Recomendados = leve.

## Experiencia de uso, accesibilidad y flujos (Build y Review de pantallas)
Resumen propio de las skills `accessibility`, `browser-qa` y `click-path-audit` de ECC (MIT).
- **Carga**: skeletons con la forma del contenido en listados y detalle (no spinners de página entera); el spinner queda para botones que esperan.
- **Contraste**: texto normal 4,5:1 y texto grande 3:1 contra su fondo; nunca solo el color para dar información.
- **Teclado**: todo lo que se toca se puede usar con Tab, Enter y Espacio, con el foco visible; nada de `div` con `onclick` sin `role` y teclado.
- **Lectores de pantalla**: `label` en cada campo, `alt` descriptivo en fotos de producto, avisos con `role="status"` o `role="alert"`.
- **Movimiento**: animaciones apagadas con `prefers-reduced-motion`.
- **Recorrido de cada botón**: para cada botón nuevo, seguir qué cambia en pantalla y en el servidor y confirmar que el resultado coincide con lo que dice el botón, y que otra acción no lo deshace.
- **Prueba en navegador**: celular 360 px y escritorio 1280 px, sin errores en la consola, con la red lenta del perfil móvil de Lighthouse.

## Legales y contacto (tiendas online en Argentina)
- Pie con razón social, CUIT, dirección, teléfono o WhatsApp y email del comercio.
- Páginas de términos, privacidad (con la lista de a quién se comparten los datos: cobro, factura, envío, hosting) y cambios y devoluciones.
- **Botón de arrepentimiento** visible en la página principal, sin pedir registro, que devuelve un código de trámite (Res. 424/2020).
- Los textos legales son base: el comercio los revisa con su contador o abogado.
