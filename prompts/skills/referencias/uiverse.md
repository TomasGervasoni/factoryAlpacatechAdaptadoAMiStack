# Referencia: Uiverse (uiverse.io) y otras librerías de UI

Uiverse es la única de las cinco librerías que encaja con el stack (HTML/CSS/JS plano): sus elementos son HTML + CSS sueltos, publicados con licencia MIT. Las otras cuatro (Vengeance UI, Animate UI, Forge UI, UI Lora) son de React/Tailwind/Motion: se usan solo como **referencia visual** (mirar y rehacer con CSS propio), nunca se copia ni se instala su código. Animate UI además es MIT + Commons Clause (no se puede revender).

## Cómo usar un elemento de Uiverse (botón, input, toggle, loader, card)
1. Copiar solo el HTML y el CSS del elemento. Nada de scripts, fuentes externas ni CDNs.
2. Reemplazar todos los colores, radios, sombras y tiempos por las variables del tema (`--color-primario`, `--radio-md`, `--transicion-normal`, etc.). Ningún hex suelto.
3. Renombrar las clases al prefijo del componente para que no choquen (`.btn-pagar`, no `.button`).
4. Pasar los criterios de `reglas-diseno.md`: contraste ≥ 4,5:1, foco visible, objetivo táctil ≥ 44 px, `prefers-reduced-motion` que apague la animación sin ocultar nada.
5. Nada de animaciones infinitas en pantallas de trabajo (caja, panel); los loaders solo mientras algo carga de verdad.
6. Dejar el crédito en un comentario arriba del CSS: `/* Basado en uiverse.io/<autor>/<elemento> (MIT) */`.

## Dónde sirve más
- Tienda: botones de compra, toggles de talle/color, estados de carga del botón de pagar.
- Panel del dueño: toggles e inputs. Mantener la sobriedad: un solo elemento llamativo por pantalla.
