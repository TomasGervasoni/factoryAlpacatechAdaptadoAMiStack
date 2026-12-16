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

    [Fact]
    public void Leer_SeparaPlanillaDeClientesDeLaDeProductos()
    {
        var d = Carpeta();
        File.WriteAllText(Path.Combine(d, "articulos.csv"), "sku,nombre,precio\nA1,Taza,250\n");
        File.WriteAllText(Path.Combine(d, "clientes.csv"), "Razón social;E-mail;Celular;DNI;Clave\nAna;ana@mail.com;351555;20123456;secreta\n");

        Assert.Equal("articulos.csv", PlanillaLector.Leer(d)!.Archivo);
        var c = PlanillaLector.Leer(d, clientes: true)!;
        Assert.Equal("clientes.csv", c.Archivo);
        Assert.Equal("nombre", c.Columnas.Single(x => x.Nombre == "Razón social").Sugerido);
        Assert.Equal("email", c.Columnas.Single(x => x.Nombre == "E-mail").Sugerido);
        Assert.Equal("telefono", c.Columnas.Single(x => x.Nombre == "Celular").Sugerido);
        Assert.Equal("documento", c.Columnas.Single(x => x.Nombre == "DNI").Sugerido);
        Assert.Null(c.Columnas.Single(x => x.Nombre == "Clave").Sugerido); // las contraseñas nunca se mapean
    }

    [Fact]
    public void Leer_SoloClientes_NoHayPlanillaDeProductos()
    {
        var d = Carpeta();
        File.WriteAllText(Path.Combine(d, "clientes.csv"), "nombre,email\nAna,ana@mail.com\n");
        Assert.Null(PlanillaLector.Leer(d));
        Assert.NotNull(PlanillaLector.Leer(d, clientes: true));
    }

    [Fact]
    public void InvertirMapeo_Clientes_SoloCamposDeClientes()
    {
        var m = PlanillaLector.InvertirMapeo(new Dictionary<string, string?> { ["Mail"] = "email", ["Nom"] = "nombre", ["pvp"] = "precio", ["Clave"] = "password" }, clientes: true);
        Assert.Equal(2, m.Count);
        Assert.Equal("Mail", m["email"]);
        Assert.Equal("Nom", m["nombre"]);
    }

    [Fact]
    public void AplicarMarca_EscribeMapeoDeClientesAparte()
    {
        var root = Carpeta();
        var datos = Path.Combine(root, "in");
        Directory.CreateDirectory(datos);
        File.WriteAllText(Path.Combine(datos, "clientes.csv"), "Nom,Mail\nAna,ana@mail.com\n");
        EnlatadoBase.AplicarMarca(root, new EnlatadoBase.MarcaCliente(null, null, null, null, null, null, datos, MapeoClientes: new() { ["nombre"] = "Nom", ["email"] = "Mail" }));
        var json = File.ReadAllText(Path.Combine(root, "datos-cliente", "mapeo-clientes.json"));
        Assert.Contains("\"email\": \"Mail\"", json);
        Assert.False(File.Exists(Path.Combine(root, "datos-cliente", "mapeo.json")));
    }
}
