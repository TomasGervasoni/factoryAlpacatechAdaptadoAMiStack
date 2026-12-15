using Factory.Core.Services;
using MiniExcelLibs;

namespace Factory.Core.Tests;

public sealed class PlanillaLectorTests
{
    private static string Carpeta() { var d = Path.Combine(Path.GetTempPath(), "pl-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(d); return d; }

    [Fact]
    public void Leer_Csv_ReturnsSuggestedFieldAndExamples()
    {
        var d = Carpeta();
        File.WriteAllText(Path.Combine(d, "export.csv"), "sku_art,desc_corta,pvp,existencia,color\nA1,Taza,250,12,rojo\nA2,Plato,300,5,azul\n");
        var v = PlanillaLector.Leer(d)!;
        Assert.Equal("export.csv", v.Archivo);
        Assert.Equal("codigo", v.Columnas.Single(c => c.Nombre == "sku_art").Sugerido);
        Assert.Equal("precio", v.Columnas.Single(c => c.Nombre == "pvp").Sugerido);
        Assert.Null(v.Columnas.Single(c => c.Nombre == "color").Sugerido);
        Assert.Equal(["A1", "A2"], v.Columnas.Single(c => c.Nombre == "sku_art").Ejemplos);
    }

    [Fact]
    public void Leer_Excel_Works()
    {
        var d = Carpeta();
        var rows = new[] { new { codigo = "X1", nombre = "Remera", precio = 1000, stock = 4 } };
        MiniExcel.SaveAs(Path.Combine(d, "productos.xlsx"), rows);
        var v = PlanillaLector.Leer(d)!;
        Assert.Equal(["codigo", "nombre", "precio", "stock"], v.Columnas.Select(c => c.Nombre).ToArray());
        Assert.Equal("stock", v.Columnas.Single(c => c.Nombre == "stock").Sugerido);
        Assert.Equal("Remera", v.Columnas.Single(c => c.Nombre == "nombre").Ejemplos[0]);
    }

    [Fact]
    public void Leer_FolderWithoutSheet_ReturnsNull() => Assert.Null(PlanillaLector.Leer(Carpeta()));

    [Fact]
    public void InvertirMapeo_DropsNoUsarAndUnknownFields()
    {
        var m = PlanillaLector.InvertirMapeo(new Dictionary<string, string?> { ["sku"] = "codigo", ["color"] = null, ["x"] = "inventado", ["pvp"] = "precio" });
        Assert.Equal(2, m.Count);
        Assert.Equal("sku", m["codigo"]);
        Assert.Equal("pvp", m["precio"]);
    }

    [Fact]
    public void AplicarMarca_WritesAcceptedMapeoOverSuggestion()
    {
        var root = Carpeta();
        var datos = Path.Combine(root, "in");
        Directory.CreateDirectory(datos);
        File.WriteAllText(Path.Combine(datos, "e.csv"), "sku,nombre,precio\nA,B,1\n");
        EnlatadoBase.AplicarMarca(root, new EnlatadoBase.MarcaCliente(null, null, null, null, null, null, datos, new() { ["codigo"] = "sku", ["precio"] = "precio", ["nombre"] = "nombre" }));
        var json = File.ReadAllText(Path.Combine(root, "datos-cliente", "mapeo.json"));
        Assert.Contains("\"codigo\": \"sku\"", json);
    }
}
