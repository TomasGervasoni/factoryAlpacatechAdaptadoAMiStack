namespace Factory.Core.Tests;

using System.Text.Json.Nodes;
using Factory.Core.Services;
using Xunit;

public sealed class CarpetasClientesTests
{
    private static string FactoryFalso()
    {
        var root = Path.Combine(Path.GetTempPath(), "factory-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "src"));
        File.WriteAllText(Path.Combine(root, "Factory.sln"), "");
        return root;
    }

    [Fact]
    public void Crear_GivesEachClientItsOwnFolder_EvenWithTheSameName()
    {
        var factory = FactoryFalso();
        var a = CarpetasClientes.Crear(factory, "Lola Indumentaria");
        var b = CarpetasClientes.Crear(factory, "Lola Indumentaria");

        Assert.Equal(Path.Combine(factory, "sistemas-clientes", "lola-indumentaria"), a);
        Assert.Equal(Path.Combine(factory, "sistemas-clientes", "lola-indumentaria-2"), b);
        Assert.True(Directory.Exists(a) && Directory.Exists(b));
    }

    [Fact]
    public void TwoClients_NeitherWritesIntoTheOtherNorIntoFactory()
    {
        var factory = FactoryFalso();
        var antesFactory = Directory.GetFiles(factory, "*", SearchOption.AllDirectories)
            .Where(f => !f.Contains(CarpetasClientes.Raiz)).OrderBy(f => f).ToArray();

        string Generar(string nombre, string color)
        {
            var dir = CarpetasClientes.Crear(factory, nombre);
            var shared = Path.Combine(dir, "src", "Web", "public", "shared");
            Directory.CreateDirectory(shared);
            File.WriteAllText(Path.Combine(shared, "marca.json"), "{\"nombre\":\"Mi Local\"}");
            EnlatadoBase.AplicarMarca(dir, new EnlatadoBase.MarcaCliente([1], ".png", null, null, nombre, null, null, null,
                nombre, [2], ".svg", color, "Lora", null));
            return dir;
        }

        var a = Generar("Lola", "#7a1f3d");
        var b = Generar("Bruma Ropa", "#1f4e3d");

        string Nombre(string dir) => JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "src", "Web", "public", "shared", "marca.json")))!["nombre"]!.GetValue<string>();
        Assert.Equal("Lola", Nombre(a));
        Assert.Equal("Bruma Ropa", Nombre(b));

        var archivosA = Directory.GetFiles(a, "*", SearchOption.AllDirectories);
        var archivosB = Directory.GetFiles(b, "*", SearchOption.AllDirectories);
        Assert.All(archivosA, f => Assert.StartsWith(a + Path.DirectorySeparatorChar, f));
        Assert.All(archivosB, f => Assert.StartsWith(b + Path.DirectorySeparatorChar, f));
        Assert.False(a.StartsWith(b + Path.DirectorySeparatorChar) || b.StartsWith(a + Path.DirectorySeparatorChar));

        var despuesFactory = Directory.GetFiles(factory, "*", SearchOption.AllDirectories)
            .Where(f => !f.Contains(CarpetasClientes.Raiz)).OrderBy(f => f).ToArray();
        Assert.Equal(antesFactory, despuesFactory);
    }

    [Fact]
    public void EsDeFactory_BlocksFactoryAndItsFolders_ButNotClientFolders()
    {
        var factory = FactoryFalso();
        Assert.True(CarpetasClientes.EsDeFactory(factory, factory));
        Assert.True(CarpetasClientes.EsDeFactory(factory, factory + Path.DirectorySeparatorChar));
        Assert.True(CarpetasClientes.EsDeFactory(factory, Path.Combine(factory, "src")));
        Assert.True(CarpetasClientes.EsDeFactory(factory, Path.Combine(factory, "sistemas-clientes")));
        Assert.False(CarpetasClientes.EsDeFactory(factory, Path.Combine(factory, "sistemas-clientes", "lola")));
        Assert.False(CarpetasClientes.EsDeFactory(factory, factory + "-otro"));
        Assert.False(CarpetasClientes.EsDeFactory(factory, Path.GetTempPath()));
    }

    [Theory]
    [InlineData("Lola Indumentaria", "lola-indumentaria")]
    [InlineData("  Ñandú & Café!! ", "nandu-cafe")]
    [InlineData("../../etc", "etc")]
    [InlineData("", "cliente")]
    [InlineData(null, "cliente")]
    public void Slug_IsSafeFolderName(string? texto, string esperado) => Assert.Equal(esperado, CarpetasClientes.Slug(texto));
}
