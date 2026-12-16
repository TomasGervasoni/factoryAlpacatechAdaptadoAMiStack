namespace Factory.Core.Services;

using System.Text;
using System.Text.Json;

/// <summary>Guía "click por click" para que el cliente pruebe a mano el sistema entregado (va dentro de qa-notes.md).</summary>
public static class ManualTestGuide
{
    public static string Build(string? criteriaJson)
    {
        var sb = new StringBuilder();
        sb.AppendLine("## Guía de prueba manual (click por click)");
        sb.AppendLine();
        sb.AppendLine("### Antes de empezar");
        sb.AppendLine("1. Abrí una terminal en la carpeta del sistema y ejecutá `dotnet run --project src/Api`.");
        sb.AppendLine("2. Abrí el navegador en la dirección que muestra la terminal (por ejemplo `http://localhost:5000`).");
        sb.AppendLine("3. Iniciá sesión con el usuario administrador que creaste con `crear-admin`.");
        sb.AppendLine("4. Si ves un error al entrar, anotá el texto exacto y pasalo a quien armó el sistema.");
        sb.AppendLine();

        var n = 0;
        if (!string.IsNullOrWhiteSpace(criteriaJson))
        {
            using var doc = JsonDocument.Parse(criteriaJson);
            if (doc.RootElement.TryGetProperty("Criteria", out var items) || doc.RootElement.TryGetProperty("criteria", out items))
            {
                foreach (var c in items.EnumerateArray())
                {
                    var desc = (c.TryGetProperty("Description", out var d) || c.TryGetProperty("description", out d) ? d.GetString() : null) ?? "";
                    if (desc.Length == 0)
                    {
                        continue;
                    }

                    n++;
                    sb.AppendLine($"### Prueba {n}");
                    sb.AppendLine($"1. Pantalla: entrá a la sección del menú donde se usa esta función.");
                    sb.AppendLine($"2. Qué hacer: {desc}");
                    sb.AppendLine("3. Qué escribir: usá datos de prueba simples (por ejemplo un nombre y un número cualquiera).");
                    sb.AppendLine($"4. Qué deberías ver: {desc}");
                    sb.AppendLine("5. Resultado: ☐ Anduvo   ☐ No anduvo (anotá qué viste)");
                    sb.AppendLine();
                }
            }
        }

        if (n == 0)
        {
            sb.AppendLine("No hay criterios de aceptación guardados: probá a mano las funciones del pedido original y anotá qué ves.");
        }

        sb.AppendLine("### Antes de entregar: pasos de publicación (los hacés vos)");
        sb.AppendLine("1. HTTPS: en tu hosting activá el certificado gratis (Let's Encrypt, o el que da Cloudflare/Vercel/Netlify) para el dominio del cliente.");
        sb.AppendLine("2. HTTPS: en la configuración del sistema poné `Seguridad:ForzarHttps` en `true` y reiniciá. Probá que `http://dominio` te lleve a `https://dominio`.");
        sb.AppendLine("3. Velocidad: ejecutá `node scripts/verificar-web.mjs https://dominio --lcp` y confirmá que la carga en celular sea menor a 2,5 segundos.");
        sb.AppendLine("4. Search Console: entrá a https://search.google.com/search-console, tocá \"Agregar propiedad\" y elegí \"Prefijo de la URL\" con la dirección del sitio.");
        sb.AppendLine("5. Search Console: elegí el método \"Archivo HTML\", copiá el nombre del archivo (empieza con `google` y termina en `.html`) y ponelo en `SearchConsole:ArchivoVerificacion`. Reiniciá el sistema.");
        sb.AppendLine("6. Search Console: volvé y tocá \"Verificar\". Después, en \"Sitemaps\", escribí `sitemap.xml` y tocá \"Enviar\".");
        sb.AppendLine("7. Favicon e imagen al compartir: reemplazá `favicon.ico` y `og-image.png` (1200×630) en `src/Web/public/shared/assets/` por los del cliente.");
        sb.AppendLine();

        sb.AppendLine("### Cargar los datos del cliente (si trajo planilla y fotos)");
        sb.AppendLine("1. Los archivos están en la carpeta `datos-cliente` del sistema: la planilla de productos (Excel o CSV) con su `mapeo.json` y, si el negocio trajo su base de clientes, una planilla que empieza con `clientes` y su `mapeo-clientes.json`.");
        sb.AppendLine("2. En una terminal definí `IMPORTAR_SUCURSAL_ID` (por ejemplo 1) y probá sin guardar: `dotnet run --project src/Api importar-datos datos-cliente --probar`. Leé el resumen y los avisos (filas saltadas, duplicados, emails inválidos).");
        sb.AppendLine("3. Si está bien, ejecutá lo mismo sin `--probar`. Los clientes entran sin contraseña y con las novedades apagadas: cada uno activa su cuenta desde la tienda con \"Olvidé mi contraseña / es mi primera vez\". Nunca se traen contraseñas del sistema anterior.");
        sb.AppendLine("4. Las fotos se cargan desde el panel (Productos > Editar > Foto) o con una ruta del sitio que empiece con `/`. Abrí un producto en la tienda, tocá WhatsApp en \"Compartir\" y confirmá que la vista previa muestra la foto del producto.");
        sb.AppendLine();
        sb.AppendLine("### Si el cliente ya tiene su propia base de datos o sistema");
        sb.AppendLine("1. No se conecta su base al sistema: el esquema es otro. Se importa una sola vez.");
        sb.AppendLine("2. Pedile al cliente (o a su proveedor) un export a CSV con al menos: código, nombre, precio, stock y nombre de archivo de la foto. Ponelo en `datos-cliente`, junto a la carpeta de fotos. Si también exporta sus clientes, el archivo tiene que empezar con `clientes` (al menos nombre y email).");
        sb.AppendLine("3. Abrí `datos-cliente/mapeo.json` (si no está, copiá este ejemplo): a la izquierda el campo del sistema, a la derecha el nombre de la columna del cliente (para clientes es `mapeo-clientes.json`, con los campos documento, nombre, email, telefono, direccion y fecha_nacimiento). Ejemplo: `{\"codigo\":\"sku_art\",\"nombre\":\"desc_corta\",\"precio\":\"pvp\",\"stock\":\"existencia\",\"foto\":\"imagen\"}`.");
        sb.AppendLine("4. Revisá que cada columna esté bien asignada (factory la adivina por el nombre, pero puede equivocarse) y ejecutá `importar-datos` como se explicó arriba. Probá con pocas filas primero.");
        sb.AppendLine("5. Si el cliente te pasó un diagrama de clases o la lista de campos de su base, adjuntalo en los requerimientos: sirve para armar este mapeo.");
        sb.AppendLine();
        sb.AppendLine("### Al final: sitemap y Search Console");
        sb.AppendLine("1. La dirección del sitemap es `https://<dominio-del-cliente>/sitemap.xml`. Abrila en el navegador y confirmá que lista las páginas.");
        sb.AppendLine("2. Entrá a https://search.google.com/search-console, elegí la propiedad del sitio, tocá \"Sitemaps\" en el menú de la izquierda, escribí `sitemap.xml` y tocá \"Enviar\".");
        sb.AppendLine("3. Revisá que el estado diga \"Correcto\" (puede tardar unas horas).");
        sb.AppendLine();

        return sb.ToString();
    }
}
