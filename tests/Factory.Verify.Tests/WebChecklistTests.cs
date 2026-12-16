namespace Factory.Verify.Tests;

using Xunit;

public sealed class WebChecklistTests
{
    private static string Repo(bool completo)
    {
        var r = Path.Combine(Path.GetTempPath(), "web-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(r, "src", "Web", "tienda"));
        Directory.CreateDirectory(Path.Combine(r, "src", "Web", "public"));
        Directory.CreateDirectory(Path.Combine(r, "src", "Api"));
        var head = "<meta name=\"viewport\" content=\"width=device-width\"><link rel=\"icon\" href=\"/f.ico\">";
        var seo = "<title>Tienda online | Catálogo</title><meta name=\"description\" content=\"Catálogo completo con envío y retiro, pagá online de forma segura\"><meta property=\"og:title\" content=\"t\"><meta property=\"og:description\" content=\"d\"><meta property=\"og:image\" content=\"/o.png\">";
        File.WriteAllText(Path.Combine(r, "src", "Web", "tienda", "index.html"), "<html><head>" + head + (completo ? seo : "") + "</head></html>");
        if (completo)
        {
            File.WriteAllText(Path.Combine(r, "src", "Web", "public", "404.html"), "<html></html>");
            File.WriteAllText(Path.Combine(r, "src", "Api", "P.cs"), "UseHttpsRedirection 404.html /sitemap.xml /robots.txt SearchConsole:ArchivoVerificacion UseResponseCompression UseHsts");
            File.WriteAllText(Path.Combine(r, "src", "Web", "tienda", "main.js"), "skeleton #/arrepentimiento #/terminos #/privacidad");
            Directory.CreateDirectory(Path.Combine(r, "src", "Web", "public", "shared"));
            File.WriteAllText(Path.Combine(r, "src", "Web", "public", "shared", "marca.json"), "{\"nombre\":\"Lola\",\"logo\":{\"svg\":\"/shared/assets/logo-cliente.svg\"},\"colores\":{\"primario\":\"#7a1f3d\"},\"contacto\":{}}");
        }

        return r;
    }

    [Fact]
    public void CompleteSystem_PassesAllItems() =>
        Assert.All(WebChecklist.Check(Repo(true)), i => Assert.True(i.Passed, i.Name + ": " + i.Detail));

    [Fact]
    public void MissingSeo_FailsAndNamesWhatIsMissing()
    {
        var failed = WebChecklist.Check(Repo(false)).Where(i => !i.Passed).Select(i => i.Name).ToArray();
        Assert.Contains(failed, n => n.Contains("Open Graph"));
        Assert.Contains(failed, n => n.Contains("404"));
        Assert.Contains(failed, n => n.Contains("sitemap"));
    }

    [Fact]
    public void ModulesSupportedButFrontendDoesNotHideThem_Fails()
    {
        var r = Repo(true);
        File.WriteAllText(Path.Combine(r, "src", "Api", "M.cs"), "Modulos:Desactivados");
        var item = WebChecklist.Check(r).Single(i => i.Name.StartsWith("Módulos apagados"));
        Assert.False(item.Passed);

        var shared = Path.Combine(r, "src", "Web", "shared");
        Directory.CreateDirectory(shared);
        Directory.CreateDirectory(Path.Combine(r, "src", "Web", "dueno"));
        Directory.CreateDirectory(Path.Combine(r, "src", "Web", "caja"));
        File.WriteAllText(Path.Combine(shared, "modulos.js"), "ocultarAccesosApagados");
        File.WriteAllText(Path.Combine(r, "src", "Web", "dueno", "router.js"), "rutaPermitida ocultarAccesosApagados");
        File.WriteAllText(Path.Combine(r, "src", "Web", "caja", "main.js"), "moduloActivo");
        File.WriteAllText(Path.Combine(r, "src", "Web", "tienda", "main.js"), "moduloActivo");
        Assert.True(WebChecklist.Check(r).Single(i => i.Name.StartsWith("Módulos apagados")).Passed);
    }

    [Fact]
    public void NoindexOnlyCountsInRobotsMeta_AndHeavyIconosPhotoIsFlagged()
    {
        var r = Repo(true);
        var tienda = Path.Combine(r, "src", "Web", "tienda");
        File.AppendAllText(Path.Combine(tienda, "index.html"), "<p>Este texto menciona noindex</p>");
        File.WriteAllBytes(Path.Combine(tienda, "iconos-tienda.jpg"), new byte[200_000]);
        var items = WebChecklist.Check(r);
        Assert.True(items.Single(i => i.Name.StartsWith("6 ")).Passed); // la página sigue siendo pública
        Assert.False(items.Single(i => i.Name.StartsWith("3 ")).Passed);
    }

    [Fact]
    public void Tienda_WithoutLegalesSkeletonsOrLimits_Fails()
    {
        var r = Repo(true);
        File.WriteAllText(Path.Combine(r, "src", "Web", "tienda", "main.js"), "<img src=\"a.jpg\" alt=\"\">");
        File.WriteAllText(Path.Combine(r, "src", "Api", "C.cs"), "MapPost(\"/checkout\", X)");
        var failed = WebChecklist.Check(r).Where(i => !i.Passed).Select(i => i.Name).ToArray();
        Assert.Contains("Carga con skeletons", failed);
        Assert.Contains("Fotos de producto con alt", failed);
        Assert.Contains("Legales y botón de arrepentimiento", failed);
        Assert.Contains("Límites en checkout y webhook", failed);
    }

    [Fact]
    public void NoWebFolder_DoesNotApply() =>
        Assert.False(WebChecklist.Applies(Path.GetTempPath() + "no-web-" + Guid.NewGuid()));

    [Fact]
    public void RealEnlatadoLimpio_PassesIfPresent()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "EnlatadoLimpio")))
        {
            dir = Path.GetDirectoryName(dir);
        }

        if (dir is null) return; // no está en esta máquina
        var path = Path.Combine(dir, "EnlatadoLimpio");
        if (!WebChecklist.Applies(path)) return;
        // El enlatado limpio trae la marca de ejemplo a propósito: esos puntos se cumplen recién en el sistema de un cliente.
        Assert.All(WebChecklist.Check(path).Where(i => !MarcaDeCliente.Contains(i.Name)), i => Assert.True(i.Passed, i.Name + ": " + i.Detail));
    }

    private static readonly string[] MarcaDeCliente = ["Marca del cliente (no la de ejemplo)", "Logo del cliente"];

    [Fact]
    public void Tienda_WithExampleBrandOrUnreadableColor_Fails()
    {
        var r = Repo(true);
        File.WriteAllText(Path.Combine(r, "src", "Web", "public", "shared", "marca.json"),
            "{\"nombre\":\"Mi Local\",\"logo\":{\"svg\":\"/shared/assets/logo.svg\"},\"colores\":{\"primario\":\"#f9d71c\"},\"contacto\":{}}");
        var failed = WebChecklist.Check(r).Where(i => !i.Passed).Select(i => i.Name).ToArray();
        Assert.Contains("Marca del cliente (no la de ejemplo)", failed);
        Assert.Contains("Logo del cliente", failed);
        Assert.Contains("Color principal legible con texto blanco", failed);
    }

    [Fact]
    public void RepoInsideFolderNamedPublic_StillFindsItsPages()
    {
        var raiz = Path.Combine(Path.GetTempPath(), "public_html-" + Guid.NewGuid().ToString("N"));
        var r = Path.Combine(raiz, "repo");
        Directory.CreateDirectory(Path.Combine(r, "src", "Web", "tienda"));
        File.WriteAllText(Path.Combine(r, "src", "Web", "tienda", "index.html"), "<meta name=\"viewport\" content=\"width=device-width\">");
        Assert.True(WebChecklist.Check(r).Single(i => i.Name.Contains("iewport", StringComparison.OrdinalIgnoreCase)).Passed);
    }
}
