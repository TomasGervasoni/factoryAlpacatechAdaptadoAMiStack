# Cómo usar la Factory desde el celular

Esta guía te explica cómo guardar Reels (y cualquier link) en la bandeja de referencias de la Factory usando tu celular. Funciona en **Android** e **iPhone**.

---

## Android — Compartir nativo + PWA instalable

### 1. Abrí la Factory en Chrome
- Entrá a `http://<tu-ip>:5080` (o `https://<tu-dominio>` si usás Tailscale/Cloudflare Tunnel).
- Asegurate de que cargue bien y veas la lista de tickets.

### 2. Instalá la app
- En Chrome, tocá el menú ⋮ (tres puntos) > **Instalar app** / **Añadir a pantalla de inicio**.
- Confirmá. Ahora tenés un ícono "Factory" en tu launcher, como cualquier app.
- Al abrirla desde el ícono, se ve a pantalla completa (sin barra de Chrome).

### 3. Guardá un Reel desde Instagram (o TikTok, YouTube, etc.)
1. Abrí la app de Instagram / TikTok / YouTube.
2. En el Reel / video / Short, tocá el botón **Compartir** (flecha o avioncito de papel).
3. En el menú de compartir, buscá **Factory** (el ícono gris con la F blanca).
   - Si no aparece la primera vez, tocá "Más" o los tres puntos y habilitalo.
4. Tocá **Factory**.
5. Se abre la pantalla de compartir de la Factory, extrae el link automáticamente y te muestra: **Guardado ✓** con un botón **Ver bandeja**.
6. Tocá **Ver bandeja** para ir directo a la sección Referencias del panel.

### 4. También podés guardar desde el panel
- Abrí la app Factory (el ícono instalado).
- Bajá a la sección **Referencias** en la barra lateral.
- Pegá el link en "Pegá el link del Reel", agregá una nota si querés, y tocá **Guardar**.

---

## iPhone — Atajo de iOS (Shortcuts)

En iOS no hay "Web Share Target" nativo para PWA, así que usamos un **Atajo (Shortcut)** que hace POST a `/api/referencias`.

### 1. Creá el atajo
1. Abrí la app **Atajos** (Shortcuts).
2. Tocá **+** (arriba a la derecha) > **Añadir acción**.
3. Buscá y seleccioná **"Obtener contenido de URL"** (Get Contents of URL).
4. Configurá la acción:
   - **URL**: `http://<tu-ip>:5080/api/referencias` (o tu dominio HTTPS)
   - **Método**: `POST`
   - **Encabezados (Headers)**: 
     - `Content-Type` → `application/json`
   - **Cuerpo de la solicitud (Request Body)**: **JSON** > tocá el diccionario y agregá:
     - `url` → **Variable mágica** > **Entrada del atajo** (Shortcut Input) > **URL**
     - `nota` → **Preguntar cada vez** (Ask Each Time) > dejá el campo vacío para que sea opcional
   - **Obtener**: **Contenido** (o "Response Body")

5. Tocá el botón **⋯** (arriba a la derecha) > **Detalles** > activá **Mostrar en hoja de compartir** (Show in Share Sheet).
6. En **Tipos de contenido aceptados**, seleccioná **URLs** y **Texto**.
7. Poné un nombre: **"Guardar en Factory"**.
8. Tocá **OK** / **Listo**.

### 2. Usá el atajo desde Instagram / TikTok / Safari
1. En el Reel / video, tocá **Compartir** > **Más** (tres puntos) > habilitá **Guardar en Factory**.
2. Volvé a **Compartir** > ahora verás **Guardar en Factory** en la lista.
3. Tocalo.
4. Si el contenido compartido tiene un link, el atajo lo manda a la Factory.
   - Te va a pedir la **nota** (opcional). Poné lo que quieras o cancelá para dejarla vacía.
5. Listo. El link queda guardado en la bandeja.

### 3. También podés usar el atajo desde "Compartir" en Safari
- Estás en Safari, ves un link interesante > Compartir > **Guardar en Factory** > misma experiencia.

---

## Qué pasa con los links guardados

- Van a la sección **Referencias** del panel (barra lateral, debajo de los tickets).
- Cada entrada muestra: el link (clickeable, abre en pestaña nueva), tu nota, la fecha/hora y el estado (**pendiente**).
- Estado **pendiente** = recién guardado, esperando a que Tomás lo revise.
- Más adelante (p10) el estado pasará a **analizada** cuando Codex procese el Reel y genere el análisis.
- Podés borrar cualquier entrada con el botón 🗑️ de la derecha.

---

## Requisitos técnicos

| Plataforma | Qué necesita |
|------------|--------------|
| **Android** | Chrome 75+, HTTPS (o localhost/http://IP en red local), manifest.webmanifest + sw.js + íconos (ya incluidos). |
| **iPhone** | iOS 13+, app Atajos, acceso a la red local o HTTPS. |

> **Nota sobre HTTPS**: Para que "Instalar app" y "Compartir nativo" funcionen bien en Android, el panel debe servirse por **HTTPS**. En red local con `http://IP` Chrome a veces deja instalar, pero el Share Target nativo **requiere HTTPS**. Usá **Tailscale** (te da `https://<tu-máquina>.ts.net`) o **Cloudflare Tunnel** para exponer el puerto 5080 con HTTPS válido.

---

## Solución de problemas

| Problema | Qué hacer |
|----------|-----------|
| No aparece "Factory" en el menú Compartir de Android | Verificá que la PWA esté instalada (ícono en launcher). Si no, volvé a "Instalar app" en Chrome. |
| El atajo de iPhone falla con "No se pudo conectar" | Chequeá que la IP/dominio sea accesible desde el iPhone (misma Wi-Fi o Tailscale). Probá abrir la URL en Safari primero. |
| El link no se extrae bien en el atajo | El atajo usa "Entrada del atajo > URL". Si compartís desde Instagram, a veces pasa texto plano. En ese caso, la Factory igual extrae el primer link que encuentra en el texto. |
| "Guardado ✓" no aparece en Android | El endpoint `/compartir` devuelve HTML. Si ves JSON, revisá que el `manifest.webmanifest` tenga `share_target` bien configurado (action: "/compartir", method: "GET"). |

---

## Próximos pasos (p10)

- **Análisis automático**: Codex va a leer los Reels de la bandeja, transcribirlos, extraer ideas y generar specs.
- **Estado "analizada"**: Cuando el análisis termine, el estado cambia y te avisa (push notification en p9o3).
- **Desde la bandeja al ticket**: Un click y se crea el ticket con el spec ya armado.

---

*Última actualización: 2026-12-14 — Factory seniority-factory*