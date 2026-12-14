namespace Factory.Core.Tests;

using Factory.Core.Services;
using Xunit;

public sealed class RuleSelectorTests
{
    [Fact]
    public void IsFrontTask_CssFile_ReturnsTrue()
    {
        Assert.True(RuleSelector.IsFrontTask("backend", ["styles.css"]));
    }

    [Fact]
    public void IsFrontTask_HtmlFile_ReturnsTrue()
    {
        Assert.True(RuleSelector.IsFrontTask("backend", ["index.html"]));
    }

    [Fact]
    public void IsFrontTask_JsFile_ReturnsTrue()
    {
        Assert.True(RuleSelector.IsFrontTask("backend", ["script.js"]));
    }

    [Fact]
    public void IsFrontTask_CsFile_ReturnsFalse()
    {
        Assert.False(RuleSelector.IsFrontTask("backend", ["Program.cs"]));
    }

    [Fact]
    public void IsFrontTask_TypeFrontend_ReturnsTrue()
    {
        Assert.True(RuleSelector.IsFrontTask("frontend", []));
    }

    [Fact]
    public void IsFrontTask_TypeUi_ReturnsTrue()
    {
        Assert.True(RuleSelector.IsFrontTask("ui", []));
    }

    [Fact]
    public void IsFrontTask_TypeBackend_ReturnsFalse()
    {
        Assert.False(RuleSelector.IsFrontTask("backend", ["Program.cs"]));
    }

    [Fact]
    public void MentionsPayments_PagoConMercadoPago_ReturnsTrue()
    {
        Assert.True(RuleSelector.MentionsPayments("Pago con MercadoPago"));
    }

    [Fact]
    public void MentionsPayments_Catalogo_ReturnsFalse()
    {
        Assert.False(RuleSelector.MentionsPayments("catálogo"));
    }

    [Fact]
    public void MentionsPayments_Pagos_ReturnsTrue()
    {
        Assert.True(RuleSelector.MentionsPayments("Sistema de pagos"));
    }

    [Fact]
    public void MentionsPayments_MercadoPago_ReturnsTrue()
    {
        Assert.True(RuleSelector.MentionsPayments("MercadoPago integration"));
    }

    [Fact]
    public void MentionsPayments_MercadoPagoWithSpace_ReturnsTrue()
    {
        Assert.True(RuleSelector.MentionsPayments("Mercado Pago"));
    }

    [Fact]
    public void MentionsPayments_Checkout_ReturnsTrue()
    {
        Assert.True(RuleSelector.MentionsPayments("Checkout flow"));
    }

    [Fact]
    public void MentionsPayments_Payment_ReturnsTrue()
    {
        Assert.True(RuleSelector.MentionsPayments("Payment processing"));
    }

    [Fact]
    public void MentionsPayments_CaseInsensitive_ReturnsTrue()
    {
        Assert.True(RuleSelector.MentionsPayments("PAGO CON MERCADOPAGO"));
        Assert.True(RuleSelector.MentionsPayments("pago"));
        Assert.True(RuleSelector.MentionsPayments("Checkout"));
    }
}
