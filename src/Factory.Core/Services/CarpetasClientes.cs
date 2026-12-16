namespace Factory.Core.Services;

using System.Diagnostics;
using System.Text.RegularExpressions;

/// <summary>
/// Dónde quedan los sistemas que genera factory cuando no se elige carpeta: cada cliente en su propia carpeta
/// dentro de sistemas-clientes/ (ignorada por git), nunca encima de los archivos de factory ni de otro cliente.
/// </summary>
public static class CarpetasClientes
{
    public const string Raiz = "sistemas-clientes";

    private static readonly object Candado = new();

    /// <summary>Crea sistemas-clientes/&lt;cliente&gt;; si ya existe, usa &lt;cliente&gt;-2, -3... Deja un repo git vacío para las fases que lo usan.</summary>
    public static string Crear(string factoryRoot, string cliente)
    {
        var baseDir = Path.Combine(Path.GetFullPath(factoryRoot), Raiz);
        var slug = Slug(cliente);
        string dir;
        lock (Candado)
        {
            Directory.CreateDirectory(baseDir);
            dir = Path.Combine(baseDir, slug);
            for (var n = 2; Directory.Exists(dir) || File.Exists(dir); n++)
            {
                dir = Path.Combine(baseDir, $"{slug}-{n}");
            }

            Directory.CreateDirectory(dir);
        }

        IniciarGit(dir);
        return dir;
    }

    /// <summary>True si la carpeta es factory o está dentro de factory, salvo las carpetas de clientes.</summary>
    public static bool EsDeFactory(string factoryRoot, string carpeta)
    {
        var raiz = Path.TrimEndingDirectorySeparator(Path.GetFullPath(factoryRoot));
        var c = Path.TrimEndingDirectorySeparator(Path.GetFullPath(carpeta));
        bool Dentro(string padre) => c.Equals(padre, StringComparison.OrdinalIgnoreCase) || c.StartsWith(padre + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        var clientes = Path.Combine(raiz, Raiz);
        return Dentro(raiz) && !(c.StartsWith(clientes + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>"Lola Indumentaria Ñ" → "lola-indumentaria-n".</summary>
    public static string Slug(string? texto)
    {
        // A mano: con InvariantGlobalization, Normalize no saca las tildes.
        var sinTildes = new string((texto ?? "").ToLowerInvariant().Select(ch => SinTilde.TryGetValue(ch, out var r) ? r : ch).ToArray());
        var s = Regex.Replace(sinTildes, "[^a-z0-9]+", "-").Trim('-');
        if (s.Length > 40) s = s[..40].TrimEnd('-');
        return s.Length == 0 ? "cliente" : s;
    }

    private static readonly Dictionary<char, char> SinTilde = "áàäâãéèëêíìïîóòöôõúùüûñç".Zip("aaaaaeeeeiiiiooooouuuunc").ToDictionary(x => x.First, x => x.Second);

    private static void IniciarGit(string dir)
    {
        try
        {
            var psi = new ProcessStartInfo("git") { WorkingDirectory = dir, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            psi.ArgumentList.Add("init");
            psi.ArgumentList.Add("-q");
            using var p = Process.Start(psi);
            p?.WaitForExit(15_000);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Sin git instalado la carpeta igual sirve; las fases que usan git lo van a avisar.
        }
    }
}
