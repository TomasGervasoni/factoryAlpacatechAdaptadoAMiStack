namespace Factory.Core.Tests;

using Factory.Core.Services;
using Xunit;

public sealed class PaletaTests
{
    [Fact]
    public void Desde_KeepsReadableColor_AndDerivesHoverAndClaro()
    {
        var p = Paleta.Desde("#7a1f3d");
        Assert.Equal("#7a1f3d", p.Primario);
        Assert.False(p.Oscurecido);
        Assert.True(Paleta.Contraste(p.Hover, "#ffffff") > Paleta.Contraste(p.Primario, "#ffffff"));
        Assert.True(Paleta.Contraste(p.Claro, "#ffffff") < 1.5);
    }

    [Theory]
    [InlineData("#f9d71c")] // amarillo: ilegible con texto blanco
    [InlineData("#fff")]
    [InlineData("#7FB3D5")]
    public void Desde_DarkensUntilWhiteTextIsReadable(string color)
    {
        var p = Paleta.Desde(color);
        Assert.True(p.Oscurecido);
        Assert.True(Paleta.Contraste(p.Primario, "#ffffff") >= Paleta.ContrasteMinimo);
    }

    [Theory]
    [InlineData("#7a1f3d", true)]
    [InlineData("#abc", true)]
    [InlineData("7a1f3d", false)]
    [InlineData("#7a1f3", false)]
    [InlineData("red", false)]
    [InlineData(null, false)]
    public void EsColor_OnlyAcceptsHex(string? valor, bool esperado) => Assert.Equal(esperado, Paleta.EsColor(valor));
}
