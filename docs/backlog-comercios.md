# Backlog: necesidades del dueño con varias sucursales (pedido de Tomás, 2026-12-14)

Reparto: lo que es producto del comercio va al **enlatado**; lo que es capacidad de generar, plantilla o verificación va a la **factory**.

## ENLATADO (producto) — encolar después de p7n; antes revisar qué cubre ya multi-sucursal y stock (p7a-f)
Se guarda acá porque el enlatado tiene una tanda corriendo con guard: crear archivos en su carpeta ahora haría fallar la tarea. Moverlo a `EcommercewebYnetcore/docs/build/PEDIDOS.md` al terminar la tanda.
1. **Caja diaria por sucursal**: ingresos por medio de pago y cierre (arqueo) que cuadre.
2. **Stock por sucursal con transferencias**: faltantes, sobrantes y pasar mercadería de una a otra.
3. **Panel comparativo de sucursales**: ventas, ticket promedio, mejor y peor, en un solo panel.
4. **Cuentas corrientes**: deudas de clientes y deudas con proveedores.
5. **Control de empleados**: quién vendió qué, quién abrió y cerró cada caja.

## FACTORY (capacidad)
- Que la plantilla "Base común" y el modo "A medida" incluyan estos 5 módulos del enlatado como opciones por ticket (multi-sucursal sí/no).
- Que la fase de verificación revise que el panel del dueño muestre los KPIs de la skill `kpis-tienda` (caja, stock, comparativo, cuentas, empleados).
- Que `checklist-web-cliente` y la revisión legal (`legal-ar-software`) corran sobre cada sitio generado.
- Entra después de p9m, antes de p12.

## Copia en limpio del enlatado (decisión de Tomás)

La factory NO trabaja sobre el repo del enlatado: trabaja sobre una copia en limpio, sin la parte de aprendizaje.

- Excluir de la copia: `CLAUDE.md` (modo profesor), `docs/learning/`, `scripts/learn_*.py`, `scripts/fix_learning_agents.py`, `scripts/restore_agents.py`, `scripts/verify_agents.ps1`, `docs/build/RESUMEN-FINAL.md` (sección "Lo Aprendido"), `logs/`, `.git`.
- Conservar: `src/`, `tests/`, `docker-compose*`, `Dockerfile`, `docs/arquitectura/` (sin las secciones "modo profesor").
- Lo hace un script de la factory (`export-limpio`), a correr tras terminar la cadena del enlatado y antes de generar sitios de clientes. Pendiente de crear; va como ticket antes de p12.
- El enlatado original conserva el modo profesor; solo se copia hacia la factory.

## Ticket FACTORY: cobros y vencimientos (pedido de Tomás)

1. **Cobro mensual a clientes**: suscripciones de Mercado Pago (débito automático). Webhook que marca cada cliente como pagado o atrasado en el panel.
2. **Hosting**: control de vencimientos y cobros de cada proveedor, con aviso si un cobro falla o algo está por vencer.
3. **Cobro fallido de un cliente**: días de gracia configurables, aviso al cliente, luego pausa de su sitio con página "servicio suspendido". Reactivación automática al pagar. El contrato debe fijar los días de gracia.
4. **Credenciales**: tarjetas, tokens y claves de Mercado Pago/hosting los carga Tomás en `.env`; el código solo los lee.
5. **Gratis primero**: probar con el modo de pruebas (sandbox) de Mercado Pago antes de cobrar real.
Ubicación: después de p9m, antes de p12.
