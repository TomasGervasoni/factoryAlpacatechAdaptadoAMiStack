namespace Factory.Verify;

using System.Text.RegularExpressions;
using Factory.Core.Services;

public sealed record WebCheckItem(string Name, bool Passed, string Detail);

/// <summary>
/// Control estático (sin levantar el sistema) de lo que prometen los planes: celular, metas SEO/Open Graph, favicon, 404,
/// robots/sitemap, HTTPS preparado y fotos livianas. Si el sistema no tiene frontend (src/Web), no aplica.
/// </summary>
public static class WebChecklist
{
    // Si el sistema soporta Modulos:Desactivados, el frontend tiene que usarlo en panel, caja y tienda.
    private static bool ModulosOcultos(string repo, string web, string api)
    {
        if (!api.Contains("Modulos:Desactivados")) return true;
        string Read(params string[] p) { var f = Path.Combine(new[] { web }.Concat(p).ToArray()); return File.Exists(f) ? File.ReadAllText(f) : ""; }
        return Read("shared", "modulos.js").Contains("ocultarAccesosApagados")
            && Read("dueno", "router.js").Contains("rutaPermitida")
            && Read("dueno", "router.js").Contains("ocultarAccesosApagados")
            && Read("caja", "main.js").Contains("moduloActivo")
            && Read("tienda", "main.js").Contains("moduloActivo");
    }

    // Se mira la ruta relativa a src/Web: así un repo que vive en una carpeta llamada "public" no descarta todas las páginas.
    private static bool EsPaginaPropia(string web, string archivo)
    {
        var partes = Path.GetRelativePath(web, archivo).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return !partes.Contains("node_modules") && partes[0] != "public";
    }

    public static bool Applies(string repo) => Directory.Exists(Path.Combine(repo, "src", "Web"));

    public static IReadOnlyList<WebCheckItem> Check(string repo)
    {
        var web = Path.Combine(repo, "src", "Web");
        var pages = Directory.GetFiles(web, "index.html", SearchOption.AllDirectories)
            .Where(f => EsPaginaPropia(web, f)).ToArray();
        var publicPages = pages.Where(f => !Regex.IsMatch(File.ReadAllText(f), @"<meta(?=[^>]*name=[""'](robots|googlebot|bingbot)[""'])(?=[^>]*content=[""'][^""']*noindex)[^>]*>", RegexOptions.IgnoreCase)).ToArray();
        var api = Directory.Exists(Path.Combine(repo, "src", "Api"))
            ? string.Join("\n", Directory.GetFiles(Path.Combine(repo, "src", "Api"), "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
                .Select(File.ReadAllText))
            : "";

        bool All(Func<string, bool> p) => pages.Length > 0 && pages.All(f => p(File.ReadAllText(f)));
        bool AllPublic(Func<string, bool> p) => publicPages.Length > 0 && publicPages.All(f => p(File.ReadAllText(f)));

        // Tienda online (enlatado): solo aplica si existe src/Web/tienda.
        var tiendaDir = Path.Combine(web, "tienda");
        var tienda = Directory.Exists(tiendaDir)
            ? string.Join("\n", Directory.GetFiles(tiendaDir, "*.*", SearchOption.AllDirectories)
                .Where(f => Regex.IsMatch(f, @"\.(js|html)$") && !f.Contains("node_modules") && !f.Contains(".test."))
                .Select(File.ReadAllText))
            : null;
        var marca = Path.Combine(web, "public", "shared", "marca.json");
        var compose = Path.Combine(repo, "docker-compose.yml");
        var identidad = LeerMarca(marca);

        var imgs = Directory.GetFiles(web, "*.*", SearchOption.AllDirectories)
            .Where(f => !f.Contains("node_modules") && Regex.IsMatch(f, @"\.(jpe?g|png)$", RegexOptions.IgnoreCase)
                        && !Path.GetFileName(f).StartsWith("og-image") && !Regex.IsMatch(Path.GetFileNameWithoutExtension(f), @"^(favicon|icon|apple-touch-icon)([-_.][a-z0-9]+)*$", RegexOptions.IgnoreCase))
            .Where(f => new FileInfo(f).Length > 150_000).ToArray();

        return
        [
            new("1 Diseño para celular (meta viewport)", All(h => h.Contains("name=\"viewport\"")), "Cada index.html necesita <meta name=\"viewport\">."),
            new("3 Fotos livianas (WebP/AVIF)", imgs.Length == 0, imgs.Length == 0 ? "Sin fotos pesadas." : "Convertí a WebP/AVIF: " + string.Join(", ", imgs.Select(Path.GetFileName))),
            new("5 Favicon", All(h => h.Contains("rel=\"icon\"")), "Falta <link rel=\"icon\">."),
            new("6 Imagen al compartir (Open Graph)", AllPublic(h => h.Contains("og:image") && h.Contains("og:title") && h.Contains("og:description")), "Las páginas públicas necesitan og:title, og:description y og:image."),
            new("7 Página 404 con la marca", File.Exists(Path.Combine(web, "public", "404.html")) && api.Contains("404.html"), "Falta public/404.html o el código que la sirve."),
            new("8 Título y descripción para Google", AllPublic(h => Regex.IsMatch(h, @"<title>[^<]{10,}</title>") && Regex.IsMatch(h, "name=\"description\" content=\"[^\"]{40,}")), "Título (10+ caracteres) y descripción (40+) en cada página pública."),
            new("9 sitemap.xml y robots.txt", api.Contains("/sitemap.xml") && api.Contains("/robots.txt"), "Faltan los endpoints /sitemap.xml y /robots.txt."),
            new("4 HTTPS preparado (redirección)", api.Contains("UseHttpsRedirection"), "Falta app.UseHttpsRedirection (activable con Seguridad:ForzarHttps)."),
            new("Módulos apagados ocultos (menú, links, entrada directa, caja y tienda)", ModulosOcultos(repo, web, api), "Con módulos apagados, el panel, la caja y la tienda deben ocultar accesos y avisar en la entrada directa (shared/modulos.js)."),
            new("Fotos a WebP en carpeta por producto", !api.Contains("ImagenService") || api.Contains("/imagen") && api.Contains("principal.webp"), "El sistema convierte fotos pero falta la subida /imagen o la carpeta por producto."),
            new("Compartir producto con su foto (Open Graph)", !api.Contains("/compartir/producto") || api.Contains("og:image"), "Falta og:image en la página de compartir producto."),
            new("10 Search Console (archivo de verificación)", api.Contains("SearchConsole:ArchivoVerificacion"), "Falta soportar SearchConsole:ArchivoVerificacion."),
            new("Servidor: compresión y HSTS", api.Contains("UseResponseCompression") && api.Contains("UseHsts"), "Falta app.UseResponseCompression o app.UseHsts (con Seguridad:ForzarHttps)."),
            new("Producción en docker-compose", !File.Exists(compose) || File.ReadAllText(compose).Contains("Production"), "docker-compose.yml tiene que levantar con ASPNETCORE_ENVIRONMENT=Production."),
            new("Límites en checkout y webhook", (!api.Contains("\"/checkout\"") || api.Contains("RequireRateLimiting(\"checkout\")")) && (!api.Contains("\"/webhook") || api.Contains("RequireRateLimiting(\"webhook\")")), "El checkout y los webhooks necesitan RequireRateLimiting."),
            new("Carga con skeletons", tienda is null || tienda.Contains("skeleton"), "La tienda tiene que mostrar skeletons mientras carga catálogo y producto."),
            new("Fotos de producto con alt", tienda is null || !Regex.IsMatch(tienda, "<img[^>]*alt=\"\""), "Hay fotos de la tienda con alt vacío: poné el nombre del producto."),
            new("Legales y botón de arrepentimiento", tienda is null || (tienda.Contains("/arrepentimiento") && tienda.Contains("/terminos") && tienda.Contains("/privacidad")), "Faltan términos, privacidad o el botón de arrepentimiento en la tienda."),
            new("Datos de contacto del comercio", tienda is null || File.Exists(marca) && File.ReadAllText(marca).Contains("\"contacto\""), "public/shared/marca.json necesita la sección contacto (razón social, CUIT, dirección, teléfono, email)."),
            new("Marca del cliente (no la de ejemplo)", tienda is null || identidad.Nombre is { Length: > 0 } n && n != "Mi Local", "marca.json sigue con el nombre de ejemplo: cargá el nombre de la marca al crear el ticket."),
            new("Logo del cliente", tienda is null || identidad.Logo is { Length: > 0 } l && l != EnlatadoBase.LogoEjemplo, "La tienda muestra el logo de ejemplo: subí el logo del cliente al crear el ticket."),
            new("Color principal legible con texto blanco", tienda is null || Paleta.EsColor(identidad.Primario) && Paleta.Contraste(identidad.Primario!, "#ffffff") >= Paleta.ContrasteMinimo, "El color principal de marca.json no llega a 4.5:1 con texto blanco (botones y links ilegibles)."),
        ];
    }

    private sealed record Identidad(string? Nombre, string? Logo, string? Primario);

    private static Identidad LeerMarca(string marcaPath)
    {
        try
        {
            if (!File.Exists(marcaPath) || System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(marcaPath)) is not System.Text.Json.Nodes.JsonObject m) return new(null, null, null);
            return new(m["nombre"]?.GetValue<string>(), m["logo"]?["svg"]?.GetValue<string>(), m["colores"]?["primario"]?.GetValue<string>());
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException)
        {
            return new(null, null, null);
        }
    }
}
