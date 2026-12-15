namespace Factory.Dashboard;

using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;

/// <summary>
/// Represents a reference item in the inbox (e.g., an Instagram Reel link saved from mobile).
/// </summary>
/// <param name="Id">Unique identifier</param>
/// <param name="Url">The saved URL (http/https)</param>
/// <param name="Nota">Optional user note</param>
/// <param name="GuardadoEn">UTC timestamp when saved</param>
/// <param name="Estado">Status: "pendiente" (initial), later "analizada" (p10)</param>
internal sealed record ReferenceItem(string Id, string Url, string? Nota, DateTime GuardadoEn, string Estado);

/// <summary>
/// Thread-safe inbox for storing reference links (Reels, etc.) with atomic JSON persistence.
/// </summary>
internal sealed class ReferenceInbox
{
    private readonly string _dataDir;
    private readonly string _bandejaPath;
    private readonly ConcurrentDictionary<string, ReferenceItem> _items = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true };

    internal static readonly Regex UrlRegex = new(
        @"https?://[^\s<>""{}|\\^`\[\]]+",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public ReferenceInbox(string dataDir)
    {
        _dataDir = dataDir;
        var referenciasDir = Path.Combine(dataDir, "referencias");
        Directory.CreateDirectory(referenciasDir);
        _bandejaPath = Path.Combine(referenciasDir, "bandeja.json");
        Load();
    }

    /// <summary>
    /// Adds a new reference or returns existing one if URL already exists.
    /// </summary>
    /// <param name="url">URL to save (must be http/https). If text contains a URL, the first one is extracted.</param>
    /// <param name="nota">Optional note</param>
    /// <returns>(item, isNew) where isNew=false if URL already existed</returns>
    /// <exception cref="ArgumentException">If no valid URL found</exception>
    public (ReferenceItem Item, bool IsNew) Add(string url, string? nota)
    {
        var extractedUrl = ExtractFirstUrl(url);
        if (string.IsNullOrWhiteSpace(extractedUrl) || !IsValidHttpUrl(extractedUrl))
        {
            throw new ArgumentException("URL inválida", nameof(url));
        }

        var normalizedUrl = NormalizeUrl(extractedUrl);

        // Check for duplicate
        var existing = _items.Values.FirstOrDefault(i => i.Url.Equals(normalizedUrl, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            return (existing, false);
        }

        var item = new ReferenceItem(
            Id: Guid.NewGuid().ToString("N")[..12],
            Url: normalizedUrl,
            Nota: string.IsNullOrWhiteSpace(nota) ? null : nota.Trim(),
            GuardadoEn: DateTime.UtcNow,
            Estado: "pendiente");

        _items[item.Id] = item;
        Save();
        return (item, true);
    }

    /// <summary>
    /// Gets all references, newest first.
    /// </summary>
    public IReadOnlyList<ReferenceItem> GetAll() => _items.Values
        .OrderByDescending(i => i.GuardadoEn)
        .ToArray();

    /// <summary>
    /// Deletes a reference by ID.
    /// </summary>
    public bool Delete(string id)
    {
        if (_items.TryRemove(id, out _))
        {
            Save();
            return true;
        }
        return false;
    }

    private void Load()
    {
        if (!File.Exists(_bandejaPath))
        {
            return;
        }

        try
        {
            var json = File.ReadAllText(_bandejaPath);
            var items = JsonSerializer.Deserialize<ReferenceItem[]>(json) ?? [];
            foreach (var item in items)
            {
                _items[item.Id] = item;
            }
        }
        catch (JsonException)
        {
            // Corrupted file - start fresh
        }
    }

    private void Save()
    {
        // Todo el ciclo (snapshot, tmp, move) bajo el lock: sin esto dos requests pisan el mismo .tmp.
        _writeLock.Wait();
        try
        {
            var items = _items.Values.OrderByDescending(i => i.GuardadoEn).ToArray();
            var json = JsonSerializer.Serialize(items, _jsonOptions);
            var tempPath = _bandejaPath + ".tmp";
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, _bandejaPath, overwrite: true);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    internal static string? ExtractFirstUrl(string input)
    {
        var match = UrlRegex.Match(input);
        return match.Success ? match.Value : null;
    }

    internal static bool IsValidHttpUrl(string url)
    {
        return Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }

    internal static string NormalizeUrl(string url)
    {
        // Ensure trailing slash for Instagram reel URLs for consistent duplicate detection
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            var normalized = uri.GetLeftPart(UriPartial.Path);
            if (!normalized.EndsWith('/') && uri.Host.Contains("instagram.com", StringComparison.OrdinalIgnoreCase))
            {
                normalized += "/";
            }
            return normalized + uri.Query + uri.Fragment;
        }
        return url;
    }
}

/// <summary>
/// Minimal API endpoints for ReferenceInbox.
/// </summary>
internal static class ReferenceInboxEndpoints
{
    public static IResult CreateReference(
        CreateReferenceRequest request,
        ReferenceInbox inbox)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.Url))
        {
            return Results.BadRequest(new { error = "url es obligatoria" });
        }

        try
        {
            var (item, isNew) = inbox.Add(request.Url, request.Nota);
            return isNew
                ? Results.Created($"/api/referencias/{item.Id}", item)
                : Results.Ok(item);
        }
        catch (ArgumentException ex)
        {
            return Results.BadRequest(new { error = ex.Message });
        }
    }

    public static IResult ListReferences(ReferenceInbox inbox)
    {
        return Results.Ok(inbox.GetAll());
    }

    public static IResult DeleteReference(string id, ReferenceInbox inbox)
    {
        return inbox.Delete(id)
            ? Results.NoContent()
            : Results.NotFound();
    }

    public static IResult ShareTarget(
        string? url,
        string? text,
        string? title,
        ReferenceInbox inbox,
        HttpContext context)
    {
        // Web Share Target: extracts URL from url, text, or title parameters
        var sourceUrl = url ?? ExtractFirstUrl(text ?? "") ?? ExtractFirstUrl(title ?? "");

        if (string.IsNullOrWhiteSpace(sourceUrl) || !IsValidHttpUrl(sourceUrl))
        {
            return Results.Content(GetShareHtml("Error: no se encontró un link válido", null), "text/html; charset=utf-8");
        }

        var (item, _) = inbox.Add(sourceUrl, null);
        var backUrl = $"{context.Request.Scheme}://{context.Request.Host}/#referencias";
        return Results.Content(GetShareHtml("Guardado ✓", backUrl), "text/html; charset=utf-8");
    }

    private static string GetShareHtml(string message, string? backUrl)
    {
        var backButton = backUrl is not null
            ? $"<a href=\"{backUrl}\" class=\"btn\">Ver bandeja</a>"
            : "";
        return $@"<!DOCTYPE html>
<html lang=""es"">
<head>
  <meta charset=""UTF-8"">
  <meta name=""viewport"" content=""width=device-width, initial-scale=1.0"">
  <title>Factory – Compartir</title>
  <style>
    * {{ box-sizing: border-box; margin: 0; padding: 0; }}
    body {{
      background: #1a1b1e; color: #ececee; font-family: ui-sans-serif, system-ui, -apple-system, sans-serif;
      min-height: 100vh; display: flex; align-items: center; justify-content: center; padding: 20px;
    }}
    .card {{
      background: #222326; border: 1px solid #303236; border-radius: 12px; padding: 32px;
      text-align: center; max-width: 360px; width: 100%;
    }}
    .msg {{ font-size: 18px; font-weight: 600; margin-bottom: 20px; }}
    .btn {{
      display: inline-block; padding: 12px 24px; background: #55575e; color: #fff;
      border-radius: 8px; text-decoration: none; font-weight: 600; border: none; cursor: pointer;
    }}
    .btn:hover {{ background: #5f6168; }}
  </style>
</head>
<body>
  <div class=""card"">
    <div class=""msg"">{message}</div>
    {backButton}
  </div>
</body>
</html>";
    }

    private static string? ExtractFirstUrl(string input)
    {
        var match = ReferenceInbox.UrlRegex.Match(input);
        return match.Success ? match.Value : null;
    }

    private static bool IsValidHttpUrl(string url)
    {
        return Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }
}

internal sealed record CreateReferenceRequest(string? Url, string? Nota);
