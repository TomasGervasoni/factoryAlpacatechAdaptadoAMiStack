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
            Arguments = $"-y @google/stitch generate --prompt \"{EscapeArg(prompt)}\" --out-dir \"{EscapeArg(outDir)}\"",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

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

        return new StitchResult(true, [.. screens], [.. images], null);
    }

    private static string EscapeArg(string arg)
    {
        if (string.IsNullOrEmpty(arg))
        {
            return "\"\"";
        }

        var needsQuotes = arg.Contains(' ') || arg.Contains('"') || arg.Contains('\'');
        var escaped = arg.Replace("\"", "\\\"");

        return needsQuotes ? $"\"{escaped}\"" : escaped;
    }
}
