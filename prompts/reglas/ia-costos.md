# Reglas: costo de los agentes de IA (factory y el bot del cliente)

Resumen propio de las skills `cost-aware-llm-pipeline` y `prompt-caching-strategy` de ECC (MIT). Aplica a los agentes de factory y a cualquier bot que se entregue al cliente.

1. **Modelo según la tarea**: empezar por el modelo más barato que la resuelva y subir solo cuando la tarea lo pide (código grande, revisión de seguridad, decisiones de negocio). Dejar registrado qué modelo se eligió y por qué, para ajustar con datos.
2. **Tope de gasto**: cada ticket y cada conversación del bot tienen un tope de tokens o de plata; si se pasa, se corta y se avisa, no se sigue gastando.
3. **Costo por usuario**: medir tokens de entrada, de salida y leídos de caché por ticket y por cliente final; con eso se calcula el costo por usuario que se le cobra al cliente.
4. **Caché de prompts**: lo fijo va primero y no cambia entre llamadas (instrucciones, reglas, catálogo del cliente); lo variable (pedido, mensaje del usuario) va al final. Sin fechas ni ids al principio del prompt, porque rompen la caché.
5. **Reintentos**: solo ante fallas transitorias (red, límite de uso, error del servidor), con espera creciente y tope. Nunca reintentar un error de validación o de autenticación.
6. **Medir antes de prometer**: el ahorro por caché se informa con números reales (tokens leídos de caché / tokens de entrada); sin tráfico medido, se dice que es una estimación.
7. **Separación por cliente**: la caché y el contexto de un cliente nunca se mezclan con los de otro.
