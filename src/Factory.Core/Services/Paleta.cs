namespace Factory.Core.Services;

using System.Globalization;
using System.Text.RegularExpressions;

/// <summary>
/// Colores de la marca del cliente: arma la paleta de botones a partir de un solo color y mide contraste (WCAG).
/// El texto de los botones primarios del enlatado es blanco y los links usan el mismo color sobre blanco,
/// por eso el principal tiene que llegar a 4.5:1 contra blanco.
/// </summary>
public static class Paleta
{
    public const double ContrasteMinimo = 4.5;

    public sealed record ColoresPrimarios(string Primario, string Hover, string Claro, bool Oscurecido);

    public static bool EsColor(string? hex) => hex is not null && Regex.IsMatch(hex.Trim(), "^#([0-9a-fA-F]{3}|[0-9a-fA-F]{6})$");

    /// <summary>Principal legible con texto blanco (se oscurece si hace falta), hover más oscuro y un claro para fondos suaves.</summary>
    public static ColoresPrimarios Desde(string hex)
    {
        var original = Parse(hex);
        var c = original;
        while (Contraste(c, (255, 255, 255)) < ContrasteMinimo)
        {
            c = Mezclar(c, (0, 0, 0), 0.05);
        }

        return new ColoresPrimarios(Hex(c), Hex(Mezclar(c, (0, 0, 0), 0.15)), Hex(Mezclar(c, (255, 255, 255), 0.88)), c != original);
    }

    public static double Contraste(string a, string b) => Contraste(Parse(a), Parse(b));

    private static double Contraste((int R, int G, int B) a, (int R, int G, int B) b)
    {
        var la = Luminancia(a);
        var lb = Luminancia(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    private static double Luminancia((int R, int G, int B) c)
    {
        static double Canal(int v)
        {
            var s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Canal(c.R)) + (0.7152 * Canal(c.G)) + (0.0722 * Canal(c.B));
    }

    private static (int R, int G, int B) Mezclar((int R, int G, int B) c, (int R, int G, int B) con, double cuanto) =>
        ((int)Math.Round(c.R + ((con.R - c.R) * cuanto)), (int)Math.Round(c.G + ((con.G - c.G) * cuanto)), (int)Math.Round(c.B + ((con.B - c.B) * cuanto)));

    private static (int R, int G, int B) Parse(string hex)
    {
        if (!EsColor(hex))
        {
            throw new ArgumentException($"'{hex}' no es un color #rrggbb.", nameof(hex));
        }

        var h = hex.Trim().TrimStart('#');
        if (h.Length == 3)
        {
            h = string.Concat(h.Select(ch => $"{ch}{ch}"));
        }

        int Canal(int i) => int.Parse(h.AsSpan(i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return (Canal(0), Canal(2), Canal(4));
    }

    private static string Hex((int R, int G, int B) c) => $"#{c.R:x2}{c.G:x2}{c.B:x2}";
}
