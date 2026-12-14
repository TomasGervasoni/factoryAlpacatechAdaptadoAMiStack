# Reglas de Pagos — MercadoPago

**Fuente**: Global Constraints (plan p9). **Obligatorias** para cualquier ticket que mencione pagos, checkout, MercadoPago.

---

## 1. Precio y total en el servidor
**Regla**: El monto a cobrar **nunca** viene del cliente (frontend, URL params, localStorage, cookies). Se calcula **100% en backend** a partir de: ítems del carrito/orden, cantidades, precios vigentes en BD, impuestos, descuentos, envío.

**Verificación en Review**:
- Buscar `transaction_amount`, `amount`, `total` en llamadas a MercadoPago SDK / API `/v1/payments` o `/checkout/preferences`.
- Confirmar que no hay `req.body.amount`, `req.query.amount`, `localStorage.getItem('total')`, `props.initialAmount`, etc.
- Verificar que el handler de preferencia/pago recalcula totales desde BD antes de crear la preferencia.

---

## 2. Aviso de pago verificado con firma de MercadoPago
**Regla**: Webhook/notificación de pago aprobado **solo** se procesa si la **firma** valida contra el **webhook secret** de la aplicación. No confiar en `status=approved` del body sin verificar firma.

**Headers requeridos**: `x-signature`, `x-request-id`, `data.id` (payment ID).
**Validación**: HMAC SHA256 del `x-request-id` + `data.id` con el webhook secret, comparado contra `x-signature`. O usar `mercadopago.webhook.verify()` del SDK oficial.

**Verificación en Review**:
- Código del webhook handler: debe rechazar (401/400) si headers faltan o firma inválida.
- Log de rechazos por firma inválida (auditoría).
- No procesar orden/factura/email sin firma válida.

---

## 3. Claves en variables de entorno
**Regla**: Estas claves **solo** en variables de entorno (`.env` local, secrets manager en prod, CI/CD secrets):
- `MERCADOPAGO_ACCESS_TOKEN` (access token de la app)
- `MERCADOPAGO_PUBLIC_KEY` (public key para frontend SDK)
- `MERCADOPAGO_WEBHOOK_SECRET` (secret para firmar webhooks)

**Nunca** en:
- Código fuente (`.cs`, `.js`, `.ts`, `.json`, `.yml`, `.config`)
- Archivos commiteados (`appsettings.json`, `package.json`, `docker-compose.yml`)
- Frontend (bundle JS, `window.__ENV__`, meta tags)
- Logs, error messages, Sentry, Datadog, etc.

**Verificación en Review**:
- `grep -r "MERCADOPAGO_" --include="*.cs" --include="*.js" --include="*.ts" --include="*.json" .` → solo `Environment.GetEnvironmentVariable("MERCADOPAGO_*")`, `process.env.MERCADOPAGO_*`, `config["MERCADOPAGO_*"]` (config carga de env).
- `.env` en `.gitignore`.
- Rotar claves si alguna vez se commiteó por error.

---

## 4. Idempotencia por ID de pago
**Regla**: Un mismo `payment_id` de MercadoPago **nunca** se procesa dos veces. Webhook puede reenviar (reintentos MP), retry de red puede duplicar request.

**Implementación**:
- Tabla `pagos_procesados` (`payment_id` PK/UNIQUE) **O** columna `mercadopago_payment_id` UNIQUE en `ordenes`.
- Check-atómico **antes** de cumplir orden/emitir factura/enviar email:
  - `INSERT INTO pagos_procesados (payment_id, procesado_en) VALUES (@id, NOW()) ON CONFLICT DO NOTHING` + `RETURNING 1` → si insertó, procesar; si conflicto, ya procesado.
  - O transacción con `SELECT FOR UPDATE` + check + insert.

**Verificación en Review**:
- Código webhook: check idempotencia **antes** de side effects (cumplir orden, factura, email, stock).
- Constraint UNIQUE en BD (migración visible).
- Test de idempotencia: mismo payment_id enviado 2x → solo 1 cumplimiento.

---

## 5. Pruebas con cuentas y tarjetas de prueba de MercadoPago
**Regla**: **Nunca** usar tarjetas reales, cuentas reales, ni dinero real en **ningún test** (unit, integration, E2E, manual, staging).

**Solo permitido**:
- Credenciales `TEST-` (access token y public key de cuenta de prueba MP).
- Tarjetas de prueba oficiales (docs MP):
  - Aprobada: `5031 7557 3453 0604` (cualquier fecha futura, cualquier CVV, cualquier DNI)
  - Rechazada: `5031 7557 3453 0612`
  - Otras: ver https://www.mercadopago.com.ar/developers/es/docs/checkout-api/test-integration/test-cards
- Usuarios de prueba: `TEST_USER_...` (creados en panel MP developers).

**Verificación en Review**:
- Config de test (`appsettings.Test.json`, `.env.test`, `jest.config.js`, `playwright.config.ts`) usa credenciales `TEST-`.
- Data-testids / fixtures de tests usan tarjetas de prueba arriba.
- Sin URLs `https://api.mercadopago.com` (prod) en tests → solo `https://api.mercadopago.com` con `TEST-` token (MP usa mismo endpoint, clave distingue).
- Documentar tarjetas de prueba en `docs/testing/pagos.md`.

---

## Resumen de verificación en Review (checklist)
- [ ] Monto calculado 100% server-side (sin input cliente)
- [ ] Webhook valida firma `x-signature` + `x-request-id` con webhook secret
- [ ] Claves `MERCADOPAGO_*` solo en env vars (grep limpio)
- [ ] Idempotencia por `payment_id` con UNIQUE constraint + check atómico
- [ ] Tests usan solo credenciales `TEST-` y tarjetas de prueba oficiales
- [ ] Docs de testing de pagos actualizadas (`docs/testing/pagos.md`)