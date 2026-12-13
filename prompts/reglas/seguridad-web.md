# Reglas: seguridad web (.NET + HTML/CSS/JS)

Se suman a Build y Review en todo ticket. Resumen propio de la skill `fabrica-segura` de la oficina y de `security-review` y `web-perimeter-owasp-2025-audit` de ECC (MIT). Review chequea cada punto y reporta `{ gravedad, regla: "seguridad/<n>", evidencia, arreglo }`.

## Build: reglas obligatorias
1. **Validación**: toda entrada (formularios, query, headers, webhooks, archivos, salida de IA) se valida en el servidor con tipos y límites (largo, rango, formato) antes de usarse o guardarse. El navegador valida solo para comodidad.
2. **SQL**: EF Core o consultas parametrizadas. Prohibido `FromSqlRaw`/`ExecuteSqlRaw` con texto concatenado o interpolado sin `FormattableString`.
3. **Auth**: contraseñas con `PasswordHasher` / Argon2 / bcrypt; JWT firmado con clave que **no** se genera en cada arranque fuera de desarrollo; vencimiento corto; en web, cookie `HttpOnly` + `Secure` + `SameSite=Lax` o `Strict`.
4. **Autorización en el servidor**: cada endpoint declara su política (`RequireAuthorization`) o `AllowAnonymous` explícito y justificado en un comentario. Un usuario nunca ve ni modifica datos de otra sucursal/empresa (filtro por tenant o RLS).
5. **Secretos**: solo variables de entorno o Docker secrets. Nada en `appsettings.json`, prompts, artefactos ni logs. `.env.example` sin valores reales.
6. **Pagos**: precio y total se calculan en el servidor; los webhooks se validan con firma **según el formato real del proveedor** y se prueban con un ejemplo real de su documentación; idempotencia por id de pago; el monto final se consulta a la API del proveedor.
7. **Salida**: escapar todo dato de usuario al pintar HTML; en JS usar `textContent`, nunca `innerHTML` con datos.
8. **Cabeceras**: `UseHsts()` + `UseHttpsRedirection()` en producción; `Content-Security-Policy` sin `unsafe-inline` en scripts; `X-Content-Type-Options: nosniff`; `Referrer-Policy: strict-origin-when-cross-origin`; `frame-ancestors 'none'` salvo que se necesite.
9. **CORS**: lista explícita de orígenes; nunca `AllowAnyOrigin` junto con credenciales.
10. **Hosts**: `AllowedHosts` con los dominios reales (nunca `*` en producción). Detrás de un proxy, `UseForwardedHeaders` con proxies conocidos, así el rate limit ve la IP real.
11. **Rate limit**: login, registro, recuperación de clave, webhooks y endpoints caros.
12. **Errores**: `ProblemDetails` sin stack trace en producción; el detalle va al log sin contraseñas, tokens ni datos de tarjeta.
13. **Entorno**: `ASPNETCORE_ENVIRONMENT=Production` en todo despliegue. Cualquier atajo "solo desarrollo" (headers de prueba, claves efímeras, usuarios semilla) tiene que estar detrás de `IsDevelopment()` y con un test que pruebe que en Production no existe.
14. **Archivos subidos**: tamaño máximo, tipo verificado por contenido, nombre generado por el servidor, guardados fuera de `wwwroot`.
15. **Dependencias**: `dotnet list package --vulnerable --include-transitive` y `npm audit --audit-level=high` sin altas ni críticas.

## Review: preguntas del revisor de seguridad
- ¿Hay algún endpoint nuevo sin política de autorización?
- ¿Algún dato llega a la base o al HTML sin validar o escapar?
- ¿Algún secreto, clave o dato personal aparece en el diff, en logs o en artefactos?
- ¿Un usuario de la sucursal A puede leer o cambiar algo de la sucursal B?
- ¿El cambio abre algo que antes estaba cerrado (CORS, hosts, `AllowAnonymous`, roles)?
- Para webhooks: ¿el test usa el formato de firma **real** del proveedor (copiado de su documentación) y no uno inventado?

Gravedad: secreto expuesto, autorización faltante, inyección o firma de pago mal validada = **grave** (frena Ship).
