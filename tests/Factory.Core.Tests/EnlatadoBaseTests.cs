namespace Factory.Core.Tests;

using System.Diagnostics;
using System.Text.Json.Nodes;
using Factory.Core.Services;
using Xunit;

public sealed class EnlatadoBaseTests
{
    private static string Manifest()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "templates", "enlatado-combos.json")))
        {
            dir = Path.GetDirectoryName(dir);
        }

        return Path.Combine(dir!, "templates", "enlatado-combos.json");
    }

    [Fact]
    public void Manifest_HasCompletoFirst_WithNoDisabledModules()
    {
        var combos = EnlatadoBase.Cargar(Manifest());
        Assert.Equal("completo", combos[0].Id);
        Assert.Empty(combos[0].Desactivados);
        Assert.True(combos.Count >= 3);
    }

    [Fact]
    public void Sugerir_PicksComboByKeywords_AndExplainsWhy()
    {
        var combos = EnlatadoBase.Cargar(Manifest());
        var s = EnlatadoBase.Sugerir(combos, "Necesito controlar el stock, cobrar con MercadoPago y ver KPIs");
        Assert.Equal("stock-mp-finanzas", s.Combo.Id);
        Assert.Contains("stock", s.Porque);
    }

    [Fact]
    public void Sugerir_NoSignals_FallsBackToCompleto()
    {
        var s = EnlatadoBase.Sugerir(EnlatadoBase.Cargar(Manifest()), "quiero algo lindo");
        Assert.Equal("completo", s.Combo.Id);
    }

    private static void Git(string dir, params string[] args)
    {
        var psi = new ProcessStartInfo("git") { WorkingDirectory = dir, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        p.WaitForExit();
        Assert.Equal(0, p.ExitCode);
    }

    [Fact]
    public async Task Copiar_UsesMainWhenItExists_NotAStaleMaster()
    {
        var root = Path.Combine(Path.GetTempPath(), "enl-main-" + Guid.NewGuid().ToString("N"));
        var src = Path.Combine(root, "src");
        var dst = Path.Combine(root, "dst");
        Directory.CreateDirectory(src);
        File.WriteAllText(Path.Combine(src, "version.txt"), "vieja");
        Git(src, "init", "-q", "-b", "master");
        Git(src, "-c", "user.name=t", "-c", "user.email=t@t", "add", ".");
        Git(src, "-c", "user.name=t", "-c", "user.email=t@t", "commit", "-q", "-m", "vieja");
        Git(src, "checkout", "-q", "-b", "main");
        File.WriteAllText(Path.Combine(src, "version.txt"), "nueva");
        Git(src, "-c", "user.name=t", "-c", "user.email=t@t", "commit", "-q", "-am", "nueva");

        Assert.Equal("main", await EnlatadoBase.RamaBaseAsync(src, default));
        await EnlatadoBase.CopiarAsync(src, dst, new EnlatadoCombo("completo", "C", "d", [], []), default);
        Assert.Equal("nueva", File.ReadAllText(Path.Combine(dst, "version.txt")));
        try { Directory.Delete(root, true); } catch { /* .git de solo lectura en Windows */ }
    }

    [Fact]
    public async Task Copiar_CopiesOnlyTrackedMaster_AndDisablesModules()
    {
        var root = Path.Combine(Path.GetTempPath(), "enl-" + Guid.NewGuid().ToString("N"));
        var src = Path.Combine(root, "src");
        var dst = Path.Combine(root, "dst");
        Directory.CreateDirectory(Path.Combine(src, "src", "Api"));
        File.WriteAllText(Path.Combine(src, "src", "Api", "appsettings.json"), "{\"Logging\":{}}");
        File.WriteAllText(Path.Combine(src, "README.md"), "hola");
        Git(src, "init", "-q", "-b", "master");
        Git(src, "-c", "user.name=t", "-c", "user.email=t@t", "add", ".");
        Git(src, "-c", "user.name=t", "-c", "user.email=t@t", "commit", "-q", "-m", "x");
        File.WriteAllText(Path.Combine(src, ".env"), "SECRETO=1"); // sin versionar: no debe copiarse

        var combo = new EnlatadoCombo("t", "T", "d", ["Arca", "Compras"], []);
        await EnlatadoBase.CopiarAsync(src, dst, combo, default);

        Assert.True(File.Exists(Path.Combine(dst, "README.md")));
        Assert.False(File.Exists(Path.Combine(dst, ".env")));
        var cfg = JsonNode.Parse(File.ReadAllText(Path.Combine(dst, "src", "Api", "appsettings.json")))!;
        Assert.Equal(["Arca", "Compras"], cfg["Modulos"]!["Desactivados"]!.AsArray().Select(x => x!.GetValue<string>()).ToArray());
        Assert.NotNull(cfg["Logging"]);
        try { Directory.Delete(root, true); } catch { /* .git de solo lectura en Windows */ }
    }

    [Fact]
    public async Task Copiar_MissingSource_FailsWithClearMessage()
    {
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            EnlatadoBase.CopiarAsync(Path.Combine(Path.GetTempPath(), "no-existe-" + Guid.NewGuid()), Path.GetTempPath(), new EnlatadoCombo("t", "T", "d", [], []), default));
        Assert.Contains("Factory:EnlatadoPath", ex.Message);
    }

    [Fact]
    public void MetasDesdeRequerimientos_CutsToGoogleLimits()
    {
        var (t, d) = EnlatadoBase.MetasDesdeRequerimientos(new string('t', 80), "  hola\n\n mundo " + new string('x', 300));
        Assert.True(t.Length <= 60);
        Assert.True(d.Length <= 155);
        Assert.StartsWith("hola mundo", d);
    }

    [Fact]
    public void AplicarMarca_SwapsFaviconOgTitleDescription_AndCopiesClientData()
    {
        var root = Path.Combine(Path.GetTempPath(), "marca-" + Guid.NewGuid().ToString("N"));
        var tienda = Path.Combine(root, "src", "Web", "tienda");
        Directory.CreateDirectory(tienda);
        File.WriteAllText(Path.Combine(tienda, "index.html"),
            "<title>Viejo</title><meta name=\"description\" content=\"viejo\"><meta property=\"og:title\" content=\"viejo\"><meta property=\"og:description\" content=\"viejo\"><meta property=\"og:image\" content=\"/shared/assets/og-image.png\"><link rel=\"icon\" href=\"/shared/assets/favicon.ico\"><img src=\"/shared/assets/logo.svg\">");
        var datos = Path.Combine(root, "in", "fotos");
        Directory.CreateDirectory(datos);
        File.WriteAllText(Path.Combine(root, "in", "p.csv"), "codigo,nombre");
        File.WriteAllText(Path.Combine(datos, "a.jpg"), "x");

        EnlatadoBase.AplicarMarca(root, new EnlatadoBase.MarcaCliente([1, 2], ".png", [3, 4], ".jpg", "Mi Tienda", "Vendemos \"cosas\" desde $1500 y $&", Path.Combine(root, "in")));

        var html = File.ReadAllText(Path.Combine(tienda, "index.html"));
        Assert.Contains("<title>Mi Tienda</title>", html);
        Assert.Contains("favicon-cliente.png", html);
        Assert.Contains("og-image-cliente.jpg", html);
        Assert.Contains("content=\"Vendemos &quot;cosas&quot; desde $1500 y $&amp;\"", html);
        Assert.Contains("/shared/assets/logo.svg", html); // el logo del header no se toca
        Assert.True(File.Exists(Path.Combine(root, "datos-cliente", "fotos", "a.jpg")));
        Assert.True(File.Exists(Path.Combine(root, "src", "Web", "public", "shared", "assets", "favicon-cliente.png")));
    }

    [Fact]
    public void SugerirMapeo_GuessesForeignColumnsBySynonym()
    {
        var m = EnlatadoBase.SugerirMapeo(["sku_art", "desc_corta", "pvp", "existencia", "imagen"]);
        Assert.Equal("sku_art", m["codigo"]);
        Assert.Equal("desc_corta", m["nombre"]);
        Assert.Equal("pvp", m["precio"]);
        Assert.Equal("existencia", m["stock"]);
        Assert.Equal("imagen", m["foto"]);
    }

    [Fact]
    public void SugerirMapeo_MatchesWholeWordsOnly()
    {
        var m = EnlatadoBase.SugerirMapeo(["codigo", "descuento", "desc larga", "PrecioVenta", "StockActual"]);
        Assert.Equal("desc larga", m["descripcion"]);
        Assert.Equal("PrecioVenta", m["precio"]);
        Assert.Equal("StockActual", m["stock"]);
        Assert.DoesNotContain("descuento", m.Values);
        Assert.Equal("SKU_ART_2", EnlatadoBase.SugerirMapeo(["SKU_ART_2"])["codigo"]);
    }

    [Fact]
    public void AplicarRubro_RopaTurnsOnAvisoSinStock_VerduleriaDoesNot()
    {
        var path = Path.Combine(Path.GetTempPath(), "rubro-" + Guid.NewGuid().ToString("N"), "appsettings.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{\"Stock\":{\"Otro\":1}}");
        Assert.False(EnlatadoBase.AplicarRubro(path, "Verdulería con venta por kilo"));
        Assert.DoesNotContain("AvisoVentaSinStockDesde", File.ReadAllText(path));
        Assert.True(EnlatadoBase.AplicarRubro(path, "Tienda de ropa con talles y colores"));
        var json = File.ReadAllText(path);
        Assert.Contains("\"AvisoVentaSinStockDesde\": 50", json);
        Assert.Contains("\"Otro\": 1", json);
    }

    [Fact]
    public void GenerarSecretos_CreatesOwnKeysPerClient_IgnoredByGit_AndKeepsExisting()
    {
        var a = Path.Combine(Path.GetTempPath(), "sec-" + Guid.NewGuid().ToString("N"));
        var b = Path.Combine(Path.GetTempPath(), "sec-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(a, "secrets"));
        File.WriteAllText(Path.Combine(a, "secrets", "admin_password.txt"), "la-del-cliente");

        var creados = EnlatadoBase.GenerarSecretos(a);
        EnlatadoBase.GenerarSecretos(b);

        Assert.DoesNotContain("admin_password.txt", creados);
        Assert.Equal("la-del-cliente", File.ReadAllText(Path.Combine(a, "secrets", "admin_password.txt")));
        Assert.Contains("secrets/", File.ReadAllText(Path.Combine(a, ".gitignore")));
        Assert.StartsWith("-----BEGIN PRIVATE KEY-----", File.ReadAllText(Path.Combine(a, "secrets", "jwt_private_key.pem")));
        Assert.NotEqual(File.ReadAllText(Path.Combine(a, "secrets", "jwt_private_key.pem")), File.ReadAllText(Path.Combine(b, "secrets", "jwt_private_key.pem")));
        var pub = File.ReadAllText(Path.Combine(a, "secrets", "vapid_public_key.txt"));
        Assert.Equal(65, Convert.FromBase64String(pub.Replace('-', '+').Replace('_', '/') + "=").Length);
    }

    [Fact]
    public void AplicarModulos_KeepsOtherModulosSettings()
    {
        var path = Path.Combine(Path.GetTempPath(), "mod-" + Guid.NewGuid().ToString("N"), "appsettings.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{\"Modulos\":{\"Otro\":true,\"Desactivados\":[\"x\"]}}");
        EnlatadoBase.AplicarModulos(path, ["arca"]);
        var json = File.ReadAllText(path);
        Assert.Contains("\"Otro\": true", json);
        Assert.Contains("arca", json);
        Assert.DoesNotContain("\"x\"", json);
    }

    [Fact]
    public void AplicarMarca_WritesSuggestedMapeoNextToClientCsv()
    {
        var root = Path.Combine(Path.GetTempPath(), "mapeo-" + Guid.NewGuid().ToString("N"));
        var datos = Path.Combine(root, "in");
        Directory.CreateDirectory(datos);
        File.WriteAllText(Path.Combine(datos, "export.csv"), "sku_art;desc_corta;pvp;existencia\nA;B;1;2\n");
        EnlatadoBase.AplicarMarca(root, new EnlatadoBase.MarcaCliente(null, null, null, null, null, null, datos));
        var json = File.ReadAllText(Path.Combine(root, "datos-cliente", "mapeo.json"));
        Assert.Contains("\"codigo\": \"sku_art\"", json);
    }

    [Fact]
    public void AplicarMarca_WritesClientIdentity_ToMarcaJsonThemeAndHtml()
    {
        var root = Path.Combine(Path.GetTempPath(), "identidad-" + Guid.NewGuid().ToString("N"));
        var web = Path.Combine(root, "src", "Web");
        Directory.CreateDirectory(Path.Combine(web, "tienda"));
        Directory.CreateDirectory(Path.Combine(web, "shared"));
        Directory.CreateDirectory(Path.Combine(web, "public", "shared"));
        File.WriteAllText(Path.Combine(web, "public", "shared", "marca.json"),
            "{\"nombre\":\"Mi Local\",\"logo\":{\"svg\":\"/shared/assets/logo.svg\"},\"colores\":{\"primario\":\"#2563eb\",\"fondo\":\"#ffffff\"},\"fuente\":{\"tamanoPequeño\":\"0.875rem\"},\"contacto\":{\"cuit\":\"\"}}");
        File.WriteAllText(Path.Combine(web, "shared", "theme.css"),
            ":root {\n  /* --color-primario: Color principal de la marca (botones)\n     usado en links */\n  --color-primario: #2563eb;\n  --color-primario-hover: #1d4ed8;\n  --color-primario-claro: #dbeafe;\n  /* --fuente-familia: Stack de fuentes. */\n  --fuente-familia: 'Inter', sans-serif;\n}\n[data-theme=\"dark\"] { --color-primario-claro: #1e3a5f; }");
        File.WriteAllText(Path.Combine(web, "tienda", "index.html"),
            "<meta name=\"theme-color\" content=\"#2563eb\" media=\"(prefers-color-scheme: light)\"><meta name=\"theme-color\" content=\"#1e3a5f\" media=\"(prefers-color-scheme: dark)\"><link rel=\"icon\" href=\"/shared/assets/logo.svg\"><img src=\"/shared/assets/logo.svg\" data-brand-logo>");

        EnlatadoBase.AplicarMarca(root, new EnlatadoBase.MarcaCliente(null, null, null, null, null, null, null, null,
            "Lola Indumentaria", [1, 2, 3], ".svg", "#7a1f3d", "Playfair Display", new EnlatadoBase.ContactoCliente("5493511234567", "hola@lola.com", null, " ")));

        var marca = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(web, "public", "shared", "marca.json")))!;
        Assert.Equal("Lola Indumentaria", marca["nombre"]!.GetValue<string>());
        Assert.Equal("Lola", marca["nombreCorto"]!.GetValue<string>());
        Assert.Equal("/shared/assets/logo-cliente.svg", marca["logo"]!["svg"]!.GetValue<string>());
        Assert.Equal("Logo de Lola Indumentaria", marca["logo"]!["alt"]!.GetValue<string>());
        Assert.Equal("#7a1f3d", marca["colores"]!["primario"]!.GetValue<string>());
        Assert.Equal("#ffffff", marca["colores"]!["fondo"]!.GetValue<string>()); // lo que no se elige queda como estaba
        Assert.StartsWith("'Playfair Display Variable'", marca["fuente"]!["familia"]!.GetValue<string>());
        Assert.Equal("0.875rem", marca["fuente"]!["tamanoPequeño"]!.GetValue<string>());
        Assert.Equal("hola@lola.com", marca["contacto"]!["email"]!.GetValue<string>());
        Assert.Null(marca["contacto"]!["direccion"]);
        Assert.True(File.Exists(Path.Combine(web, "public", "shared", "assets", "logo-cliente.svg")));

        var css = File.ReadAllText(Path.Combine(web, "shared", "theme.css"));
        Assert.Contains("  --color-primario: #7a1f3d;", css);
        Assert.Contains("/* --color-primario: Color principal de la marca (botones)", css); // los comentarios no se tocan
        Assert.Contains("--fuente-familia: 'Playfair Display Variable'", css);
        Assert.Contains("--color-primario-claro: #1e3a5f;", css); // el tema oscuro no se toca

        var html = File.ReadAllText(Path.Combine(web, "tienda", "index.html"));
        Assert.Contains("<img src=\"/shared/assets/logo-cliente.svg\"", html);
        Assert.Contains("href=\"/shared/assets/logo.svg\"", html); // el ícono de la pestaña es el favicon, aparte
        Assert.Contains("content=\"#7a1f3d\" media=\"(prefers-color-scheme: light)\"", html);
        Assert.Contains("content=\"#1e3a5f\" media=\"(prefers-color-scheme: dark)\"", html);
    }

    [Fact]
    public void AplicarMarca_WithoutIdentity_LeavesMarcaJsonUntouched()
    {
        var root = Path.Combine(Path.GetTempPath(), "sin-identidad-" + Guid.NewGuid().ToString("N"));
        var shared = Path.Combine(root, "src", "Web", "public", "shared");
        Directory.CreateDirectory(shared);
        File.WriteAllText(Path.Combine(shared, "marca.json"), "{ \"nombre\": \"Mi Local\" }");
        EnlatadoBase.AplicarMarca(root, new EnlatadoBase.MarcaCliente(null, null, null, null, null, null, null, Contacto: new EnlatadoBase.ContactoCliente(null, "", null, null)));
        Assert.Equal("{ \"nombre\": \"Mi Local\" }", File.ReadAllText(Path.Combine(shared, "marca.json")));
    }
}
