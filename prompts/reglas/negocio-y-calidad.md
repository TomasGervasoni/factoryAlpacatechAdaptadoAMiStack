# Reglas: lógica de negocio y calidad del código

Se suman a Build y Review en todo ticket. Resumen propio, con criterios de Tomás y de los revisores `csharp-reviewer` y `database-reviewer` y las skills `postgres-patterns`, `database-migrations`, `dotnet-patterns`, `csharp-testing` y `docker-patterns` de ECC (MIT, ver `prompts/skills/LICENCIAS.md`). Review reporta `{ gravedad, regla: "negocio/<n>", evidencia, arreglo }`.

## Prioridad
La lógica de negocio (ventas, stock, caja, cobros, precios, devoluciones, facturas) va **antes** que cualquier detalle de pantalla. Un error ahí le hace perder plata al cliente: cualquier hallazgo de negocio es **grave** y frena Ship.

## Lógica de negocio
1. **Plata calculada en el servidor**: precio, descuento, total e impuestos salen de la base, nunca de lo que manda el navegador. Redondeo explícito (`MidpointRounding.AwayFromZero`, 2 decimales) y `decimal`, nunca `double`.
2. **Stock coherente**: cada venta, anulación, devolución, compra y ajuste deja un movimiento de stock con referencia al documento. Anular o devolver revierte exactamente lo que se movió. Si un producto "permite sin stock", igual se registra la venta y se avisa según la configuración del rubro.
3. **Una operación, una transacción**: venta + pagos + movimientos de stock + caja se guardan juntos o no se guarda nada. Nada de llamadas a servicios externos (MercadoPago, ARCA, mails) con la transacción abierta.
4. **Idempotencia**: un mismo pago, webhook o doble clic no genera dos ventas, dos cobros ni dos descuentos de stock (clave única por id externo o por pedido).
5. **Llamadas duplicadas**: el front deshabilita el botón mientras espera; el servidor no confía en eso y valida igual.
6. **Reintentos con tope**: solo ante fallas transitorias (red, 429, 5xx), con espera creciente y un máximo (3–5). Nunca reintentar errores de validación o de autenticación.
7. **Cobros transparentes**: el cliente ve el total final con impuestos y costo de envío antes de pagar. Nada de cargos escondidos, casillas premarcadas ni suscripciones que se activan solas (patrones engañosos).
8. **Datos mínimos**: pedir solo los datos que la operación necesita y decir para qué se usan. Nada de DNI, fecha de nacimiento o teléfono "por las dudas".
9. **Tests de negocio**: cada regla de plata o stock tiene un test con números concretos (venta, anulación, devolución, sin stock, pago duplicado).

## C# y .NET
- `async` de punta a punta con `CancellationToken`; nunca `.Result`, `.Wait()` ni `async void`.
- Sin `catch { }` vacíos: se loguea con contexto o se relanza.
- `using`/`await using` para todo lo descartable; servicios por inyección de dependencias, no con `new`.
- Clases `sealed` si no se heredan; `record` para modelos de datos; nada de `dynamic`.
- Rutas de archivo que vienen del usuario: `Path.GetFullPath` y chequear que quede dentro de la carpeta permitida.
- Métodos de más de 50 líneas o más de 4 niveles de anidamiento se parten.

## Base de datos (EF Core + PostgreSQL)
- **N+1**: nada de consultas dentro de un `foreach`; traer todo junto (`Include`, `Where(ids.Contains)`) y armar un diccionario.
- Consultas de solo lectura con `AsNoTracking`.
- Índice en cada clave foránea y en las columnas que se filtran seguido; paginado por cursor (`WHERE id > @ultimo`) en listados grandes.
- Transacciones cortas; bloqueos en el mismo orden (`ORDER BY id FOR UPDATE`) para no trabarse.
- Migraciones: siempre por migración (nunca a mano), separadas de los cambios de datos, sin editar una ya aplicada; columnas nuevas con valor por defecto o nulas; índices grandes con `CREATE INDEX CONCURRENTLY`.
- RLS por sucursal: toda tabla con datos de un local filtra por su sucursal.

## Tests
- xUnit, patrón Preparar / Ejecutar / Verificar, un comportamiento por test, nombres que dicen qué se espera.
- Integración con `WebApplicationFactory` y una base PostgreSQL real (Testcontainers o el contenedor del CI), no en memoria.

## Docker
- Imagen final sin SDK (multi-stage), usuario no root, sin secretos en la imagen ni en `docker-compose.yml` (Docker secrets o variables).
- Puertos publicados solo en `127.0.0.1` cuando hay un proxy adelante; `ASPNETCORE_ENVIRONMENT=Production`.

## Dependencias
- Sin paquetes vulnerables (`dotnet list package --vulnerable --include-transitive`, `npm audit --audit-level=high`).
- Sin paquetes que no se usan (`npx depcheck` en el front; revisar `PackageReference` sin `using`).
- Versiones con soporte: .NET con soporte vigente, Node LTS, PostgreSQL con soporte. Revisar `dotnet list package --outdated` antes de entregar.
- Secretos en el historial de git: `gitleaks detect` antes de entregar; si aparece uno, se rota la clave (borrarlo del historial no alcanza).
