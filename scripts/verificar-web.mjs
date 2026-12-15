#!/usr/bin/env node
// Verifica el checklist web de un sitio de cliente. Sin dependencias (Node 20+).
// Uso: node verificar-web.mjs https://sitio-del-cliente.com [--lcp]
//  --lcp  mide el LCP con Lighthouse (npx lighthouse, gratis; necesita Chrome instalado).
// Sale con código 1 si algo obligatorio falla, así sirve como test en CI.
import { execFileSync } from 'node:child_process';

const [, , urlArg, ...flags] = process.argv;
if (!urlArg) {
  console.error('Uso: node verificar-web.mjs <url> [--lcp]');
  process.exit(2);
}
const base = new URL(urlArg);
const resultados = [];
const anotar = (item, ok, detalle = '') => resultados.push({ item, ok, detalle });

async function traer(url) {
  try {
    const r = await fetch(url, { redirect: 'follow' });
    return { status: r.status, url: r.url, texto: await r.text(), headers: r.headers };
  } catch (e) {
    return { status: 0, url, texto: '', error: String(e) };
  }
}
const buscar = (html, re) => (html.match(re) || [])[1];

const home = await traer(base.href);
const html = home.texto;

// HTTPS: el sitio final tiene que quedar en https
anotar('HTTPS', home.url.startsWith('https://'), home.url);
// Si entran por http, que redirija a https
if (base.protocol === 'https:') {
  const http = await traer(base.href.replace('https://', 'http://'));
  anotar('Redirige http → https', http.url.startsWith('https://'), http.url);
}

const titulo = buscar(html, /<title[^>]*>([^<]*)<\/title>/i);
anotar('Meta title', !!titulo && titulo.trim().length >= 10 && titulo.length <= 65, titulo ? `"${titulo.trim()}" (${titulo.trim().length} caracteres, ideal 30–60)` : 'falta');

const desc = buscar(html, /<meta[^>]+name=["']description["'][^>]+content=["']([^"']*)["']/i)
  || buscar(html, /<meta[^>]+content=["']([^"']*)["'][^>]+name=["']description["']/i);
anotar('Meta description', !!desc && desc.length >= 50 && desc.length <= 160, desc ? `${desc.length} caracteres (ideal 70–155)` : 'falta');

const og = buscar(html, /<meta[^>]+property=["']og:image["'][^>]+content=["']([^"']+)["']/i)
  || buscar(html, /<meta[^>]+content=["']([^"']+)["'][^>]+property=["']og:image["']/i);
let ogOk = false;
if (og) { const r = await fetch(new URL(og, base)).catch(() => null); ogOk = !!r && r.ok; }
anotar('Imagen Open Graph', ogOk, og ? `${og} (ideal 1200×630)` : 'falta og:image');

const favicon = buscar(html, /<link[^>]+rel=["'][^"']*icon[^"']*["'][^>]+href=["']([^"']+)["']/i) || '/favicon.ico';
const fav = await fetch(new URL(favicon, base)).catch(() => null);
anotar('Favicon', !!fav && fav.ok, favicon);

anotar('Diseño responsive (meta viewport)', /<meta[^>]+name=["']viewport["'][^>]+width=device-width/i.test(html),
  'el meta viewport es la base; revisá además en 360px, 768px y 1280px');

const imgs = [...html.matchAll(/<(?:img|source)[^>]+(?:src|srcset)=["']([^"'\s]+)/gi)].map(m => m[1]);
const viejas = imgs.filter(s => /\.(jpe?g|png|gif|bmp)(\?|$)/i.test(s));
anotar('Fotos en WebP o AVIF', viejas.length === 0,
  viejas.length ? `${viejas.length} de ${imgs.length} imágenes en formato viejo: ${viejas.slice(0, 3).join(', ')}` : `${imgs.length} imágenes revisadas`);

const p404 = await traer(new URL(`/no-existe-${Date.now()}`, base).href);
const tieneMarca = titulo && p404.texto.includes(titulo.trim().split(/[|\-–]/)[0].trim());
anotar('Página 404 propia', p404.status === 404 && p404.texto.length > 500,
  `estado ${p404.status}${p404.status !== 404 ? ' (tiene que ser 404)' : ''}${tieneMarca ? ', con la marca del cliente' : ', revisá que tenga la marca del cliente'}`);

const robots = await traer(new URL('/robots.txt', base).href);
anotar('robots.txt', robots.status === 200 && /user-agent/i.test(robots.texto), robots.status === 200 ? 'ok' : `estado ${robots.status}`);
anotar('robots.txt apunta al sitemap', /sitemap:/i.test(robots.texto), '');

const sitemapUrl = buscar(robots.texto, /sitemap:\s*(\S+)/i) || new URL('/sitemap.xml', base).href;
const sitemap = await traer(sitemapUrl);
anotar('sitemap.xml', sitemap.status === 200 && /<urlset|<sitemapindex/i.test(sitemap.texto),
  `${sitemapUrl} — acordate de cargarlo en Google Search Console (manual)`);

// SEO básico en la página
anotar('SEO: un solo <h1>', (html.match(/<h1[\s>]/gi) || []).length === 1, `${(html.match(/<h1[\s>]/gi) || []).length} h1`);
anotar('SEO: link canonical', /<link[^>]+rel=["']canonical["']/i.test(html), '');
anotar('SEO: idioma declarado', /<html[^>]+lang=/i.test(html), '');
const sinAlt = [...html.matchAll(/<img(?![^>]*\balt=)[^>]*>/gi)].length;
anotar('SEO: imágenes con alt', sinAlt === 0, sinAlt ? `${sinAlt} imágenes sin alt` : '');
anotar('SEO: datos estructurados (JSON-LD)', /application\/ld\+json/i.test(html), 'opcional pero ayuda a aparecer mejor en Google');

// Seguridad del servidor
const hsts = home.headers?.get('strict-transport-security') || '';
anotar('HSTS', /max-age=\d{7,}/i.test(hsts), hsts || 'falta la cabecera Strict-Transport-Security');
const comprimido = await fetch(base.href, { headers: { 'Accept-Encoding': 'br, gzip' } }).then(r => r.headers.get('content-encoding') || '').catch(() => '');
anotar('Compresión (br/gzip)', /br|gzip/i.test(comprimido), comprimido || 'el HTML llega sin comprimir');
const expuestos = [];
for (const ruta of ['/.git/config', '/.env', '/appsettings.json', '/appsettings.Development.json', '/docker-compose.yml']) {
  const r = await traer(new URL(ruta, base).href);
  if (r.status === 200 && !/<html/i.test(r.texto)) expuestos.push(ruta);
}
anotar('Archivos internos no expuestos', expuestos.length === 0, expuestos.length ? `se pueden bajar: ${expuestos.join(', ')}` : '.git, .env, appsettings y compose dan error');

// --lcp usa el perfil móvil de Lighthouse, que simula una red 4G lenta y un celular de gama media.
if (flags.includes('--lcp')) {
  try {
    const salida = execFileSync('npx', ['--yes', 'lighthouse', base.href, '--only-categories=performance',
      '--output=json', '--quiet', '--chrome-flags=--headless=new', '--form-factor=mobile'], { encoding: 'utf8', maxBuffer: 64 * 1024 * 1024, shell: process.platform === 'win32' });
    const lcp = JSON.parse(salida).audits['largest-contentful-paint'].numericValue / 1000;
    anotar('LCP ≤ 2,5 s (móvil)', lcp <= 2.5, `${lcp.toFixed(2)} s`);
  } catch (e) {
    anotar('LCP ≤ 2,5 s (móvil)', false, 'no se pudo medir: ¿Chrome instalado? ' + String(e).slice(0, 120));
  }
} else {
  anotar('LCP ≤ 2,5 s (móvil)', null, 'no medido: corré con --lcp');
}

const opcionales = new Set(['SEO: datos estructurados (JSON-LD)', 'SEO: link canonical']);
let fallas = 0;
for (const r of resultados) {
  const icono = r.ok === null ? '⏭️ ' : r.ok ? '✅' : opcionales.has(r.item) ? '⚠️ ' : '❌';
  if (r.ok === false && !opcionales.has(r.item)) fallas++;
  console.log(`${icono} ${r.item}${r.detalle ? ' — ' + r.detalle : ''}`);
}
console.log(fallas ? `\n${fallas} punto(s) obligatorio(s) fallan.` : '\nTodo lo obligatorio pasa.');
process.exit(fallas ? 1 : 0);
