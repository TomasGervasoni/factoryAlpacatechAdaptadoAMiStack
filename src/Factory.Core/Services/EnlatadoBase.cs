namespace Factory.Core.Services;

using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

public sealed record EnlatadoCombo(string Id, string Nombre, string Descripcion, string[] Desactivados, string[] PalabrasClave);

public sealed record ComboSugerido(EnlatadoCombo Combo, string Porque);

/// <summary>Combos de módulos del enlatado: manifiesto, sugerencia por requerimientos y copia como base de un sistema.</summary>
public static class EnlatadoBase
{
    public const string ComboCompleto = "completo";

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    public static IReadOnlyList<EnlatadoCombo> Cargar(string manifestPath)
    {
        if (!File.Exists(manifestPath))
        {
            return [new EnlatadoCombo(ComboCompleto, "Enlatado completo", "Todo el enlatado.", [], [])];
        }

        var doc = JsonSerializer.Deserialize<Manifest>(File.ReadAllText(manifestPath), Json);
        return doc?.Combos is { Length: > 0 } c ? c : [new EnlatadoCombo(ComboCompleto, "Enlatado completo", "Todo el enlatado.", [], [])];
    }

    /// <summary>Elige el combo cuyas palabras clave más aparecen en el pedido del cliente; sin señales, el completo.</summary>
    public static ComboSugerido Sugerir(IReadOnlyList<EnlatadoCombo> combos, string? requerimientos)
    {
        var texto = (requerimientos ?? "").ToLowerInvariant();
        var completo = combos.FirstOrDefault(c => c.Id == ComboCompleto) ?? combos[0];
        EnlatadoCombo? mejor = null;
        string[] hallazgos = [];
        foreach (var c in combos.Where(c => c.PalabrasClave.Length > 0))
        {
            var hits = c.PalabrasClave.Where(k => System.Text.RegularExpressions.Regex.IsMatch(texto, $@"\b{System.Text.RegularExpressions.Regex.Escape(k.ToLowerInvariant())}")).ToArray();
            if (hits.Length > hallazgos.Length)
            {
                mejor = c;
                hallazgos = hits;
            }
        }

        return mejor is null
            ? new ComboSugerido(completo, "No encontré señales claras en el pedido, así que se deja el enlatado completo.")
            : new ComboSugerido(mejor, $"El pedido menciona: {string.Join(", ", hallazgos)}.");
    }

    /// <summary>
    /// Copia la rama master de EnlatadoLimpio (solo lo versionado: nunca .env ni secretos) a destino y apaga los módulos del combo
    /// en src/Api/appsettings.json (Modulos:Desactivados).
    /// </summary>
    public static async Task CopiarAsync(string origenRepo, string destino, EnlatadoCombo combo, CancellationToken ct)
    {
        if (!Directory.Exists(Path.Combine(origenRepo, ".git")) && !File.Exists(Path.Combine(origenRepo, ".git")))
        {
            throw new InvalidOperationException($"No encuentro el enlatado en '{origenRepo}'. Configurá Factory:EnlatadoPath.");
        }

        var zip = Path.Combine(Path.GetTempPath(), $"enlatado-{Guid.NewGuid():N}.zip");
        try
        {
            var psi = new ProcessStartInfo("git") { WorkingDirectory = origenRepo, RedirectStandardError = true, UseShellExecute = false };
            foreach (var a in new[] { "archive", "--format=zip", "-o", zip, "master" })
            {
                psi.ArgumentList.Add(a);
            }

            using var p = Process.Start(psi) ?? throw new InvalidOperationException("No pude ejecutar git.");
            var err = await p.StandardError.ReadToEndAsync(ct);
            await p.WaitForExitAsync(ct);
            if (p.ExitCode != 0)
            {
                throw new InvalidOperationException($"git archive falló: {err.Trim()}");
            }

            Directory.CreateDirectory(destino);
            ZipFile.ExtractToDirectory(zip, destino, overwriteFiles: true);
        }
        finally
        {
            if (File.Exists(zip))
            {
                File.Delete(zip);
            }
        }

        AplicarModulos(Path.Combine(destino, "src", "Api", "appsettings.json"), combo.Desactivados);
        GenerarSecretos(destino);
    }

    /// <summary>
    /// Claves propias de cada cliente en secrets/ (carpeta ignorada por git): contraseñas de la base y del admin,
    /// par RSA para JWT y par VAPID para avisos push. Nunca se reusan entre clientes ni se suben al repo.
    /// El certificado de ARCA lo aporta el cliente. Devuelve los archivos creados (no pisa los que ya existen).
    /// </summary>
    public static IReadOnlyList<string> GenerarSecretos(string destino)
    {
        var dir = Path.Combine(destino, "secrets");
        Directory.CreateDirectory(dir);
        var gitignore = Path.Combine(destino, ".gitignore");
        var ignorado = File.Exists(gitignore) && File.ReadAllLines(gitignore).Any(l => l.Trim() is "secrets/" or "/secrets/" or "secrets");
        if (!ignorado)
        {
            File.AppendAllText(gitignore, Environment.NewLine + "secrets/" + Environment.NewLine);
        }

        using var rsa = System.Security.Cryptography.RSA.Create(3072);
        using var ec = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        var p = ec.ExportParameters(includePrivateParameters: true);
        static string B64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        static string Clave() => B64Url(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24));

        var archivos = new Dictionary<string, Func<string>>
        {
            ["db_password.txt"] = Clave,
            ["db_app_password.txt"] = Clave,
            ["admin_password.txt"] = Clave,
            ["jwt_private_key.pem"] = rsa.ExportPkcs8PrivateKeyPem,
            ["jwt_public_key.pem"] = rsa.ExportSubjectPublicKeyInfoPem,
            ["vapid_private_key.txt"] = () => B64Url(p.D!),
            ["vapid_public_key.txt"] = () => B64Url([0x04, .. p.Q.X!, .. p.Q.Y!]),
        };

        var creados = new List<string>();
        foreach (var (nombre, valor) in archivos)
        {
            var f = Path.Combine(dir, nombre);
            if (!File.Exists(f))
            {
                File.WriteAllText(f, valor());
                creados.Add(nombre);
            }
        }

        return creados;
    }

    public static void AplicarModulos(string appsettingsPath, string[] desactivados)
    {
        var root = File.Exists(appsettingsPath) ? JsonNode.Parse(File.ReadAllText(appsettingsPath), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject ?? new JsonObject() : new JsonObject();
        var modulos = root["Modulos"] as JsonObject ?? new JsonObject(); // conserva el resto de la sección
        modulos["Desactivados"] = new JsonArray(desactivados.Select(m => (JsonNode?)JsonValue.Create(m)).ToArray());
        root["Modulos"] = modulos;
        Directory.CreateDirectory(Path.GetDirectoryName(appsettingsPath)!);
        File.WriteAllText(appsettingsPath, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>
    /// Rubro ropa: avisar al dueño cuando una venta de un producto "permite sin stock" supera las 50 unidades
    /// (vender en masa sin stock en una tienda de ropa es raro; en una verdulería no importa).
    /// El enlatado lo lee de Stock:AvisoVentaSinStockDesde (0 = apagado).
    /// </summary>
    public static bool AplicarRubro(string appsettingsPath, string? pedido)
    {
        if (!EsRubroRopa(pedido) || !File.Exists(appsettingsPath))
        {
            return false;
        }

        var root = JsonNode.Parse(File.ReadAllText(appsettingsPath), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject ?? new JsonObject();
        var stock = root["Stock"] as JsonObject ?? new JsonObject();
        stock["AvisoVentaSinStockDesde"] = AvisoSinStockRopa;
        root["Stock"] = stock;
        File.WriteAllText(appsettingsPath, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        return true;
    }

    public const int AvisoSinStockRopa = 50;

    public static bool EsRubroRopa(string? pedido) =>
        Regex.IsMatch(pedido ?? "", @"\b(ropa|indumentaria|moda|vestimenta|talles?|remeras?|boutique)\b", RegexOptions.IgnoreCase);

    /// <summary>Lo que el cliente aporta al cargar los requerimientos (todo opcional).</summary>
    public sealed record MarcaCliente(byte[]? Favicon, string? FaviconExt, byte[]? OgImage, string? OgExt, string? Titulo, string? Descripcion, string? DatosPath, Dictionary<string, string>? Mapeo = null);

    /// <summary>Título (máx 60) y descripción (máx 155) para Google, sacados del texto de requerimientos.</summary>
    public static (string Titulo, string Descripcion) MetasDesdeRequerimientos(string titulo, string? requerimientos)
    {
        var t = titulo.Trim();
        if (t.Length > 60) t = t[..60].TrimEnd();
        var d = Regex.Replace(requerimientos ?? "", @"\s+", " ").Trim();
        if (d.Length > 155) d = d[..155].TrimEnd();
        return (t, d);
    }

    /// <summary>Aplica favicon, imagen para compartir, título y descripción a las páginas públicas y copia la carpeta de datos del cliente.</summary>
    public static void AplicarMarca(string destino, MarcaCliente marca)
    {
        var web = Path.Combine(destino, "src", "Web");
        var assets = Path.Combine(web, "public", "shared", "assets");
        Directory.CreateDirectory(assets);
        string? favicon = null, og = null;
        if (marca.Favicon is { Length: > 0 })
        {
            favicon = "favicon-cliente" + SafeExt(marca.FaviconExt, ".ico");
            File.WriteAllBytes(Path.Combine(assets, favicon), marca.Favicon);
        }

        if (marca.OgImage is { Length: > 0 })
        {
            og = "og-image-cliente" + SafeExt(marca.OgExt, ".png");
            File.WriteAllBytes(Path.Combine(assets, og), marca.OgImage);
        }

        var paginas = Directory.Exists(web) ? Directory.GetFiles(web, "*.html", SearchOption.AllDirectories).Where(f => !f.Contains("node_modules")).ToArray() : [];
        foreach (var f in paginas)
        {
            var h = File.ReadAllText(f);
            var antes = h;
            if (favicon is not null) h = h.Replace("/shared/assets/favicon.ico", "/shared/assets/" + favicon);
            if (og is not null) h = h.Replace("/shared/assets/og-image.png", "/shared/assets/" + og);
            if (f.EndsWith(Path.Combine("tienda", "index.html")))
            {
                if (!string.IsNullOrWhiteSpace(marca.Titulo))
                {
                    var t = System.Net.WebUtility.HtmlEncode(marca.Titulo);
                    h = Regex.Replace(h, "<title>[^<]*</title>", _ => $"<title>{t}</title>");
                    h = Regex.Replace(h, "(property=\"og:title\" content=\")[^\"]*", m => m.Groups[1].Value + t);
                }

                if (!string.IsNullOrWhiteSpace(marca.Descripcion))
                {
                    var d = System.Net.WebUtility.HtmlEncode(marca.Descripcion);
                    h = Regex.Replace(h, "(name=\"description\" content=\")[^\"]*", m => m.Groups[1].Value + d);
                    h = Regex.Replace(h, "(property=\"og:description\" content=\")[^\"]*", m => m.Groups[1].Value + d);
                }
            }

            if (h != antes) File.WriteAllText(f, h);
        }

        if (!string.IsNullOrWhiteSpace(marca.DatosPath) && Directory.Exists(marca.DatosPath))
        {
            CopiarCarpeta(marca.DatosPath, Path.Combine(destino, "datos-cliente"));
            EscribirMapeo(Path.Combine(destino, "datos-cliente"), marca.Mapeo);
        }
    }

    public static readonly string[] CamposDestino = ["codigo", "nombre", "descripcion", "precio", "stock", "foto"];

    private static readonly Dictionary<string, string[]> Sinonimos = new()
    {
        ["codigo"] = ["codigo", "código", "sku", "cod", "id", "articulo", "artículo", "sku_art", "referencia"],
        ["nombre"] = ["nombre", "producto", "descripcion corta", "desc_corta", "titulo", "título", "detalle", "denominacion"],
        ["descripcion"] = ["descripcion", "descripción", "desc", "desc_larga", "observaciones"],
        ["precio"] = ["precio", "pvp", "precio_venta", "precio lista", "price", "importe"],
        ["stock"] = ["stock", "existencia", "existencias", "cantidad", "qty", "saldo"],
        ["foto"] = ["foto", "imagen", "img", "fotografia", "image", "archivo_foto"],
    };

    /// <summary>Adivina qué columna del export del cliente corresponde a cada campo del enlatado (solo CSV). Siempre hay que revisarlo.</summary>
    public static Dictionary<string, string> SugerirMapeo(string[] columnas)
    {
        var res = new Dictionary<string, string>();
        foreach (var (campo, sins) in Sinonimos)
        {
            var libres = columnas.Where(c => !res.ContainsValue(c.Trim())).ToArray(); // una columna no puede ser dos campos
            var hit = libres.FirstOrDefault(c => sins.Contains(c.Trim().ToLowerInvariant()))
                      ?? libres.FirstOrDefault(c => sins.Any(x => x.Length > 3 && ContienePalabras(Palabras(c), Palabras(x)))); // palabras enteras: "descuento" no es "desc"
            if (hit is not null) res[campo] = hit.Trim();
        }

        return res;
    }

    // "PrecioVenta", "precio_venta" y "precio venta" dan ["precio", "venta"].
    private static string[] Palabras(string texto) =>
        Regex.Split(Regex.Replace(texto.Trim(), @"(\p{Ll})(\p{Lu})", "$1 $2").ToLowerInvariant(), @"[^\p{L}\p{N}]+").Where(p => p.Length > 0).ToArray();

    private static bool ContienePalabras(string[] columna, string[] sinonimo) =>
        Enumerable.Range(0, Math.Max(0, columna.Length - sinonimo.Length + 1)).Any(i => columna.Skip(i).Take(sinonimo.Length).SequenceEqual(sinonimo));

    /// <summary>Guarda el mapeo que Tomás aceptó en pantalla; sin eso, deja el sugerido (planilla Excel o CSV).</summary>
    private static void EscribirMapeo(string carpetaDatos, Dictionary<string, string>? aceptado)
    {
        var destino = Path.Combine(carpetaDatos, "mapeo.json");
        var mapeo = aceptado ?? (File.Exists(destino) ? null : PlanillaLector.Leer(carpetaDatos, 0) is { } v
            ? v.Columnas.Where(c => c.Sugerido is not null).ToDictionary(c => c.Sugerido!, c => c.Nombre) : null);
        if (mapeo is null) return;
        File.WriteAllText(destino, JsonSerializer.Serialize(mapeo, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static string SafeExt(string? ext, string porDefecto)
    {
        var e = (ext ?? "").ToLowerInvariant();
        return e is ".png" or ".ico" or ".svg" or ".jpg" or ".jpeg" or ".webp" ? e : porDefecto;
    }

    private static void CopiarCarpeta(string origen, string destino)
    {
        Directory.CreateDirectory(destino);
        foreach (var f in Directory.GetFiles(origen, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(origen, f);
            var d = Path.Combine(destino, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(d)!);
            File.Copy(f, d, overwrite: true);
        }
    }

    private sealed record Manifest(EnlatadoCombo[] Combos);
}
