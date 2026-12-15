namespace Factory.Core.Services;

using Factory.Core.Abstractions;
using Factory.Core.Models;
using Factory.Core.Services;
using System.Collections.Concurrent;
using System.Text.Json;

/// <summary>
/// Runs multiple auditor agents in parallel and merges their findings using a judge agent.
/// </summary>
public class AuditPanel
{
    private readonly IModelRouter? _modelRouter;
    private readonly bool _offline;
    private readonly PromptLibrary _prompts;
    private readonly int _maxParallel;
    private readonly Func<int, TimeSpan> _retryDelay;

    /// <summary>
    /// Initializes a new instance of the <see cref="AuditPanel"/> class.
    /// </summary>
    /// <param name="modelRouter">The model router (null for offline mode).</param>
    /// <param name="prompts">Library for loading auditor prompts.</param>
    /// <param name="maxParallel">Maximum number of auditors to run in parallel (default: 3).</param>
    /// <param name="retryDelay">Function to calculate retry delay for 429 errors. Takes attempt number (1-based) and returns delay.</param>
    /// <param name="offline">Whether to run in offline mode.</param>
    public AuditPanel(
        IModelRouter? modelRouter,
        PromptLibrary prompts,
        int maxParallel = 3,
        Func<int, TimeSpan>? retryDelay = null,
        bool offline = false)
    {
        _modelRouter = modelRouter;
        _prompts = prompts ?? throw new ArgumentNullException(nameof(prompts));
        _maxParallel = maxParallel > 0 ? maxParallel : 3;
        _retryDelay = retryDelay ?? DefaultRetryDelay;
        _offline = offline;
    }

    /// <summary>
    /// Runs all auditors against the provided material and returns a merged report.
    /// </summary>
    /// <param name="auditors">List of auditor specifications.</param>
    /// <param name="material">The material to audit (e.g., HTML/CSS/JS code, design specs).</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>An <see cref="AuditReport"/> with merged findings.</returns>
    public async Task<AuditReport> RunAsync(
        IReadOnlyList<AuditorSpec> auditors,
        string material,
        CancellationToken ct = default)
    {
        if (auditors.Count == 0)
        {
            return new AuditReport([], [], 0, 0, 0);
        }

        var semaphore = new SemaphoreSlim(_maxParallel, _maxParallel);
        var findings = new ConcurrentBag<AuditFinding>();
        var caidos = new ConcurrentBag<string>();
        var concurrentCount = 0;
        var maxConcurrentObserved = 0;

        var tasks = auditors.Select(async auditor =>
        {
            await semaphore.WaitAsync(ct);
            try
            {
                var current = Interlocked.Increment(ref concurrentCount);
                // Interlocked.Max not available in older .NET, manual implementation
                int observed;
                do
                {
                    observed = maxConcurrentObserved;
                    if (current <= observed) break;
                } while (Interlocked.CompareExchange(ref maxConcurrentObserved, current, observed) != observed);

                try
                {
                    var auditorFindings = await RunAuditorWithRetryAsync(auditor, material, ct);
                    foreach (var f in auditorFindings)
                    {
                        findings.Add(f);
                    }
                }
                catch (Exception ex) when (IsRetryable429(ex))
                {
                    // After retries exhausted, mark as caido
                    caidos.Add(auditor.Name);
                }
                catch (Exception)
                {
                    // Any other exception also marks as caido
                    caidos.Add(auditor.Name);
                }
            }
            finally
            {
                Interlocked.Decrement(ref concurrentCount);
                semaphore.Release();
            }
        });

        await Task.WhenAll(tasks);

        // Run judge to deduplicate findings
        var mergedFindings = await RunJudgeAsync(findings.ToArray(), material, ct);

        // Count severities
        var graves = mergedFindings.Count(f => f.Gravedad.Equals("grave", StringComparison.OrdinalIgnoreCase));
        var medias = mergedFindings.Count(f => f.Gravedad.Equals("media", StringComparison.OrdinalIgnoreCase));
        var leves = mergedFindings.Count(f => f.Gravedad.Equals("leve", StringComparison.OrdinalIgnoreCase));

        return new AuditReport(
            mergedFindings,
            caidos.ToArray(),
            graves,
            medias,
            leves);
    }

    private async Task<AuditFinding[]> RunAuditorWithRetryAsync(
        AuditorSpec auditor,
        string material,
        CancellationToken ct)
    {
        var systemPrompt = _prompts.Load(auditor.PromptPath);
        if (string.IsNullOrWhiteSpace(systemPrompt))
        {
            throw new InvalidOperationException($"Auditor prompt not found: {auditor.PromptPath}");
        }

        var agent = AgentFactory.CreateAgent(auditor.Name, _modelRouter, _offline);
        var context = new Dictionary<string, object>
        {
            ["system_prompt"] = systemPrompt
        };

        var attempt = 0;
        while (true)
        {
            ct.ThrowIfCancellationRequested();

            try
            {
                var response = await agent.ExecuteAsync(material, context, ct);
                return ParseFindings(response, auditor.Name, strict: true);
            }
            catch (Exception ex) when (IsRetryable429(ex) && attempt < 3)
            {
                attempt++;
                var delay = _retryDelay(attempt);
                await Task.Delay(delay, ct);
            }
        }
    }

    private static bool IsRetryable429(Exception ex)
    {
        var message = ex.Message ?? "";
        return message.Contains("429", StringComparison.OrdinalIgnoreCase)
            || (ex.InnerException?.Message?.Contains("429", StringComparison.OrdinalIgnoreCase) ?? false);
    }

    private static AuditFinding[] ParseFindings(string response, string auditorName, bool strict = false)
    {
        try
        {
            var jsonStart = response.IndexOf('[');
            var jsonEnd = response.LastIndexOf(']') + 1;
            if (jsonStart >= 0 && jsonEnd > jsonStart)
            {
                var json = response.Substring(jsonStart, jsonEnd - jsonStart);
                var options = new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                };
                var rawFindings = JsonSerializer.Deserialize<RawAuditFinding[]>(json, options);
                if (rawFindings != null)
                {
                    return rawFindings
                        .Where(f => !string.IsNullOrWhiteSpace(f.Gravedad)
                                 && !string.IsNullOrWhiteSpace(f.Regla)
                                 && !string.IsNullOrWhiteSpace(f.Evidencia)
                                 && !string.IsNullOrWhiteSpace(f.Arreglo))
                        .Select(f => new AuditFinding(
                            f.Gravedad,
                            f.Regla,
                            f.Evidencia,
                            f.Arreglo,
                            auditorName))
                        .ToArray();
                }
            }
        }
        catch when (!strict)
        {
            // Juez/fallback: ignorar errores de parseo
        }

        // Auditor con salida inválida (prosa o JSON roto): se reporta como caído, no como "sin hallazgos".
        if (strict)
        {
            throw new FormatException($"Auditor '{auditorName}' devolvió una salida que no es un array JSON de hallazgos.");
        }

        return [];
    }

    private async Task<AuditFinding[]> RunJudgeAsync(
        AuditFinding[] findings,
        string material,
        CancellationToken ct)
    {
        if (findings.Length == 0)
        {
            return [];
        }

        var judgePromptPath = "design/juez.md";
        var judgeSystemPrompt = _prompts.Load(judgePromptPath);
        if (string.IsNullOrWhiteSpace(judgeSystemPrompt))
        {
            // If no judge prompt, just deduplicate locally
            return DeduplicateLocally(findings);
        }

        var judgeAgent = AgentFactory.CreateAgent("judge", _modelRouter, _offline);
        var context = new Dictionary<string, object>
        {
            ["system_prompt"] = judgeSystemPrompt
        };

        var findingsJson = JsonSerializer.Serialize(findings.Select(f => new
        {
            f.Gravedad,
            f.Regla,
            f.Evidencia,
            f.Arreglo,
            f.Auditor
        }), new JsonSerializerOptions { WriteIndented = true });

        var prompt = $"Material:\n{material}\n\nFindings to deduplicate:\n{findingsJson}\n\nDeduplicate by Regla+Evidencia. Return ONLY a JSON array of merged findings with the same schema.";

        try
        {
            var response = await judgeAgent.ExecuteAsync(prompt, context, ct);
            var merged = ParseFindings(response, "judge");
            if (merged.Length > 0)
            {
                return merged;
            }
        }
        catch
        {
            // Judge failed, fall back to local deduplication
        }

        return DeduplicateLocally(findings);
    }

    private static AuditFinding[] DeduplicateLocally(AuditFinding[] findings)
    {
        return findings
            .GroupBy(f => (f.Regla, f.Evidencia))
            .Select(g => g.First())
            .ToArray();
    }

    private static TimeSpan DefaultRetryDelay(int attempt)
    {
        return attempt switch
        {
            1 => TimeSpan.FromSeconds(2),
            2 => TimeSpan.FromSeconds(4),
            3 => TimeSpan.FromSeconds(8),
            _ => TimeSpan.FromSeconds(8)
        };
    }

    private sealed class RawAuditFinding
    {
        public string Gravedad { get; set; } = "";
        public string Regla { get; set; } = "";
        public string Evidencia { get; set; } = "";
        public string Arreglo { get; set; } = "";
    }
}