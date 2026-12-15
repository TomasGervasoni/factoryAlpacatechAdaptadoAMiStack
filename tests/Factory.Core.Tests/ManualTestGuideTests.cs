namespace Factory.Core.Tests;

using Factory.Core.Services;
using Xunit;

public sealed class ManualTestGuideTests
{
    [Fact]
    public void Build_ListsEachCriterionWithWhatToDoAndWhatToSee()
    {
        var g = ManualTestGuide.Build("{\"FeatureId\":\"f\",\"Criteria\":[{\"Id\":\"c1\",\"Description\":\"Crear un producto\"},{\"Id\":\"c2\",\"Description\":\"Ver el stock\"}]}");
        Assert.Contains("Prueba 1", g);
        Assert.Contains("Prueba 2", g);
        Assert.Contains("Qué escribir", g);
        Assert.Contains("Qué deberías ver: Ver el stock", g);
        Assert.Contains("Anduvo", g);
        Assert.Contains("Search Console", g);
        Assert.Contains("Seguridad:ForzarHttps", g);
        Assert.Contains("https://<dominio-del-cliente>/sitemap.xml", g);
        Assert.Contains("importar-datos", g);
        Assert.Contains("mapeo.json", g);
    }

    [Fact]
    public void Build_WithoutCriteria_StillGivesStartSteps() =>
        Assert.Contains("Antes de empezar", ManualTestGuide.Build(null));

    [Fact]
    public void Build_SkipsBlankCriteria_AndKeepsMultilineInOneStep()
    {
        var g = ManualTestGuide.Build("{\"Criteria\":[{\"Description\":\"   \"},{\"Description\":\"Cargar\\n# venta\"}]}");
        Assert.Contains("Prueba 1", g);
        Assert.DoesNotContain("Prueba 2", g);
        Assert.Contains("Qué hacer: Cargar # venta", g);
    }
}
