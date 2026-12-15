# Reglas: despliegue y monitoreo (p12)

Se suman a Ship y al monitor de despliegues. Resumen propio de `canary-watch`, `production-audit` y `deployment-patterns` de ECC (MIT).

## Antes de publicar (Ship)
- `ASPNETCORE_ENVIRONMENT=Production`, secretos cargados en el hosting, `AllowedHosts` con el dominio del cliente.
- Migraciones de base aplicadas con un paso separado y con backup previo; nunca borrar columnas en el mismo despliegue que deja de usarlas.
- `/health` responde 200 y chequea la base.
- `scripts/verificar-web.mjs` en verde contra la URL publicada.
- Guardar la **línea base**: LCP, tiempo de respuesta de `/health` y de la home, cantidad de errores de consola.

## Chequeo diario por cliente (monitor)
| Nivel | Condición |
| --- | --- |
| Crítico (avisa a Tomás ya) | home o `/health` ≠ 200; API con 5xx; CSS/JS/imágenes con 4xx/5xx; LCP > 4 s; certificado HTTPS vence en < 7 días |
| Aviso (en el resumen) | LCP sube > 500 ms contra la base; tiempo de respuesta > 2× la base; uso ≥ 80 % del plan gratis (visitas, transferencia, tamaño de base); hosting que se "duerme" y tarda > 10 s en despertar |
| Info | variaciones chicas, scripts de terceros nuevos |

Cuando un cliente llega al 80 % del plan: armar la tabla Gratis / Básico / Pro con precio y fecha del precio (de `data/planes.json`) y dejarla lista para que Tomás se la mande. Nunca cambiar de plan ni cobrar sin Tomás.

## Si algo se cae
1. Reintentar el chequeo en 2 minutos (evita falsas alarmas del plan gratis que se duerme).
2. Si sigue: avisar con qué falla, desde cuándo y el último despliegue.
3. Volver a la versión anterior solo con el OK de Tomás.
