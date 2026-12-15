namespace Factory.Integrations.Stitch;

using System.Diagnostics;
using System.Net.Http;
using System.Text.Json;

/// <summary>
/// Flujo Canvas de @google/stitch 0.14.x (verificado con una key real el 2026-12-15):
/// create project --json -> create message "prompt" --wait --project id --json -> descargar screens[].htmlCode.
/// </summary>
public sealed class StitchCliClient : IStitchClient
{
    private static readonly HttpClient Http = new();

    private readonly string? _apiKey;
    private readonly StitchProcessRunner _run;
    private readonly Func<string, string, CancellationToken, Task<string>> _download;

    public StitchCliClient(
        string? apiKey,
        StitchProcessRunner run,
        Func<string, string, CancellationToken, Task<string>>? download = null)
    {
        _apiKey = apiKey;
        _run = run;
        _download = download ?? DownloadAsync;
    }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_apiKey);

    public async Task<StitchResult> GenerateAsync(string prompt, string outDir, CancellationToken ct)
    {
        if (!IsConfigured)
        {
            return new StitchResult(false, [], [], "STITCH_API_KEY not configured");
        }

        // La key va solo por entorno, nunca por argumentos.
        var project = await RunJsonAsync(["create", "project", "--title", "Factory design", "--json"], ct);
        var projectId = project.Data is { } pd ? pd.GetStringOrNull("id") : null;
        if (!project.Ok || projectId is null)
        {
            return new StitchResult(false, [], [], project.Error ?? "Stitch no devolvió el id del proyecto");
        }

        var message = await RunJsonAsync(["create", "message", prompt, "--wait", "--project", projectId, "--json"], ct);
        if (!message.Ok)
        {
            return new StitchResult(false, [], [], message.Error);
        }

        Directory.CreateDirectory(outDir);
        await File.WriteAllTextAsync(Path.Combine(outDir, "stitch-output.json"), message.Raw, ct);

        var screens = new List<string>();
        if (message.Data is { } data && data.TryGetProperty("screens", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            var i = 0;
            foreach (var screen in arr.EnumerateArray())
            {
                var url = screen.TryGetProperty("htmlCode", out var h) ? h.GetStringOrNull("downloadUrl") : null;
                if (url is null)
                {
                    continue;
                }

                var name = $"{++i:00}-{Sanitize(screen.GetStringOrNull("title") ?? "screen")}.html";
                await File.WriteAllTextAsync(Path.Combine(outDir, name), ExtractHtml(await _download(url, _apiKey!, ct)), ct);
                screens.Add(name);
            }
        }

        return screens.Count == 0
            ? new StitchResult(false, [], [], "Stitch no devolvió pantallas (ver stitch-output.json)")
            : new StitchResult(true, [.. screens], [], null);
    }

    // En Windows node a veces termina con exit != 0 (assert de libuv) DESPUÉS de imprimir el JSON bueno:
    // se confía en "success" del JSON y no en el código de salida.
    private async Task<(bool Ok, JsonElement? Data, string Raw, string? Error)> RunJsonAsync(string[] args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "npx",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var a in new[] { "-y", "@google/stitch" }.Concat(args))
        {
            psi.ArgumentList.Add(a);
        }

        psi.Environment["STITCH_API_KEY"] = _apiKey!;

        var (exit, stdout, stderr) = await _run(psi, ct);
        try
        {
            using var doc = JsonDocument.Parse(stdout);
            var root = doc.RootElement.Clone();
            if (root.TryGetProperty("success", out var s) && s.ValueKind == JsonValueKind.True)
            {
                return (true, root.TryGetProperty("data", out var d) ? d : null, stdout, null);
            }

            var msg = root.TryGetProperty("error", out var e) ? e.GetStringOrNull("message") : null;
            return (false, null, stdout, msg ?? stdout.Trim());
        }
        catch (JsonException)
        {
            return (false, null, stdout, (exit != 0 ? stderr : "salida de Stitch no es JSON: " + stdout).Trim());
        }
    }

    // La descarga devuelve JSON {"dataString": "<html>"}; si ya es HTML se usa tal cual.
    private static string ExtractHtml(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("dataString", out var ds))
            {
                return ds.GetString() ?? string.Empty;
            }
        }
        catch (JsonException)
        {
        }

        return body;
    }

    private static string Sanitize(string s) =>
        new(s.Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray());

    private static async Task<string> DownloadAsync(string url, string apiKey, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Add("X-Goog-Api-Key", apiKey);
        using var res = await Http.SendAsync(req, ct);
        res.EnsureSuccessStatusCode();
        return await res.Content.ReadAsStringAsync(ct);
    }
}

internal static class StitchJsonExtensions
{
    public static string? GetStringOrNull(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;
}
