namespace Factory.Integrations.Stitch;

using System.Diagnostics;
using System.Text;

public sealed class StitchCliClient : IStitchClient
{
    private readonly string? _apiKey;
    private readonly StitchProcessRunner _run;

    public StitchCliClient(
        string? apiKey,
        StitchProcessRunner run)
    {
        _apiKey = apiKey;
        _run = run;
    }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_apiKey);

    public async Task<StitchResult> GenerateAsync(string prompt, string outDir, CancellationToken ct)
    {
        if (!IsConfigured)
        {
            return new StitchResult(false, [], [], "STITCH_API_KEY not configured");
        }

        var psi = new ProcessStartInfo
        {
            FileName = "npx",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        // Sintaxis real de @google/stitch 0.14.1 (generate screen). ArgumentList quotea sola.
        foreach (var a in new[] { "-y", "@google/stitch", "generate", "screen", "--new-project", "Factory design", "--prompt", prompt, "--device", "DESKTOP", "--json" })
        {
            psi.ArgumentList.Add(a);
        }

        psi.Environment["STITCH_API_KEY"] = _apiKey!;

        var (exit, stdout, stderr) = await _run(psi, ct);

        if (exit != 0)
        {
            return new StitchResult(false, [], [], stderr.Trim());
        }

        var screens = new List<string>();
        var images = new List<string>();

        foreach (var line in stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (line.EndsWith(".html", StringComparison.OrdinalIgnoreCase) ||
                line.EndsWith(".htm", StringComparison.OrdinalIgnoreCase))
            {
                screens.Add(line);
            }
            else if (line.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
                     line.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ||
                     line.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase) ||
                     line.EndsWith(".webp", StringComparison.OrdinalIgnoreCase))
            {
                images.Add(line);
            }
        }

        // El CLI real devuelve JSON (ids de proyecto/pantalla), no una lista de archivos: se guarda para auditar.
        if (screens.Count == 0 && images.Count == 0 && !string.IsNullOrWhiteSpace(stdout))
        {
            Directory.CreateDirectory(outDir);
            await File.WriteAllTextAsync(Path.Combine(outDir, "stitch-output.json"), stdout, ct);
            screens.Add("stitch-output.json");
        }

        return new StitchResult(true, [.. screens], [.. images], null);
    }
}
