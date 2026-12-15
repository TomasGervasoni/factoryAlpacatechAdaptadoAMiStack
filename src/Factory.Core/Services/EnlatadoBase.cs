namespace Factory.Core.Services;

using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;

public sealed record EnlatadoCombo(string Id, string Nombre, string Descripcion, string[] Desactivados, string[] PalabrasClave);

public sealed record ComboSugerido(EnlatadoCombo Combo, string Porque);

/// <summary>Combos de módulos del enlatado: manifiesto, sugerencia por requerimientos y copia como base de un sistema.</summary>
public static class EnlatadoBase
{
    public const string ComboCompleto = "completo";

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    public static IReadOnlyList<EnlatadoCombo> Cargar(string manifestPath)
    {
        if (!File.Exists(manifestPath))
        {
            return [new EnlatadoCombo(ComboCompleto, "Enlatado completo", "Todo el enlatado.", [], [])];
        }

        var doc = JsonSerializer.Deserialize<Manifest>(File.ReadAllText(manifestPath), Json);
        return doc?.Combos is { Length: > 0 } c ? c : [new EnlatadoCombo(ComboCompleto, "Enlatado completo", "Todo el enlatado.", [], [])];
    }

    /// <summary>Elige el combo cuyas palabras clave más aparecen en el pedido del cliente; sin señales, el completo.</summary>
    public static ComboSugerido Sugerir(IReadOnlyList<EnlatadoCombo> combos, string? requerimientos)
    {
        var texto = (requerimientos ?? "").ToLowerInvariant();
        var completo = combos.FirstOrDefault(c => c.Id == ComboCompleto) ?? combos[0];
        EnlatadoCombo? mejor = null;
        string[] hallazgos = [];
        foreach (var c in combos.Where(c => c.PalabrasClave.Length > 0))
        {
            var hits = c.PalabrasClave.Where(k => System.Text.RegularExpressions.Regex.IsMatch(texto, $@"\b{System.Text.RegularExpressions.Regex.Escape(k.ToLowerInvariant())}")).ToArray();
            if (hits.Length > hallazgos.Length)
            {
                mejor = c;
                hallazgos = hits;
            }
        }

        return mejor is null
            ? new ComboSugerido(completo, "No encontré señales claras en el pedido, así que se deja el enlatado completo.")
            : new ComboSugerido(mejor, $"El pedido menciona: {string.Join(", ", hallazgos)}.");
    }

    /// <summary>
    /// Copia la rama master de EnlatadoLimpio (solo lo versionado: nunca .env ni secretos) a destino y apaga los módulos del combo
    /// en src/Api/appsettings.json (Modulos:Desactivados).
    /// </summary>
    public static async Task CopiarAsync(string origenRepo, string destino, EnlatadoCombo combo, CancellationToken ct)
    {
        if (!Directory.Exists(Path.Combine(origenRepo, ".git")) && !File.Exists(Path.Combine(origenRepo, ".git")))
        {
            throw new InvalidOperationException($"No encuentro el enlatado en '{origenRepo}'. Configurá Factory:EnlatadoPath.");
        }

        var zip = Path.Combine(Path.GetTempPath(), $"enlatado-{Guid.NewGuid():N}.zip");
        try
        {
            var psi = new ProcessStartInfo("git") { WorkingDirectory = origenRepo, RedirectStandardError = true, UseShellExecute = false };
            foreach (var a in new[] { "archive", "--format=zip", "-o", zip, "master" })
            {
                psi.ArgumentList.Add(a);
            }

            using var p = Process.Start(psi) ?? throw new InvalidOperationException("No pude ejecutar git.");
            var err = await p.StandardError.ReadToEndAsync(ct);
            await p.WaitForExitAsync(ct);
            if (p.ExitCode != 0)
            {
                throw new InvalidOperationException($"git archive falló: {err.Trim()}");
            }

            Directory.CreateDirectory(destino);
            ZipFile.ExtractToDirectory(zip, destino, overwriteFiles: true);
        }
        finally
        {
            if (File.Exists(zip))
            {
                File.Delete(zip);
            }
        }

        AplicarModulos(Path.Combine(destino, "src", "Api", "appsettings.json"), combo.Desactivados);
    }

    public static void AplicarModulos(string appsettingsPath, string[] desactivados)
    {
        var root = File.Exists(appsettingsPath) ? JsonNode.Parse(File.ReadAllText(appsettingsPath), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject ?? new JsonObject() : new JsonObject();
        root["Modulos"] = new JsonObject { ["Desactivados"] = new JsonArray(desactivados.Select(m => (JsonNode?)JsonValue.Create(m)).ToArray()) };
        Directory.CreateDirectory(Path.GetDirectoryName(appsettingsPath)!);
        File.WriteAllText(appsettingsPath, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    private sealed record Manifest(EnlatadoCombo[] Combos);
}
