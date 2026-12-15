namespace Factory.Verify;

using System.Text.Json;

public sealed record CodeRabbitFinding(string Severity, string File, string Title);

// Passed: solo si CodeRabbit corrió y no quedan critical/major. AuditFell: no pudo correr (auditoría caída: bloquea).
public sealed record CodeRabbitOutcome(bool Passed, bool AuditFell, int Rounds, IReadOnlyList<CodeRabbitFinding> Remaining, string Message);

/// <summary>
/// Paso previo al veredicto de producción: revisa con CodeRabbit CLI, hace corregir critical/major y re-revisa
/// (tope de rondas). Free plan: si topa el límite espera y reintenta en vez de fallar.
/// </summary>
public sealed class CodeRabbitGate
{
    public delegate Task<(int Exit, string Out)> ReviewRunner(CancellationToken ct);
    public delegate Task FixRunner(IReadOnlyList<CodeRabbitFinding> findings, CancellationToken ct);

    private readonly ReviewRunner _review;
    private readonly FixRunner _fix;
    private readonly int _maxRounds;
    private readonly TimeSpan _rateLimitWait;
    private readonly int _maxRateLimitWaits;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;

    public CodeRabbitGate(
        ReviewRunner review,
        FixRunner fix,
        int maxRounds = 5,
        TimeSpan? rateLimitWait = null,
        int maxRateLimitWaits = 3,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _review = review;
        _fix = fix;
        _maxRounds = maxRounds;
        _rateLimitWait = rateLimitWait ?? TimeSpan.FromMinutes(21);
        _maxRateLimitWaits = maxRateLimitWaits;
        _delay = delay ?? Task.Delay;
    }

    public async Task<CodeRabbitOutcome> RunAsync(CancellationToken ct)
    {
        IReadOnlyList<CodeRabbitFinding> blocking = [];
        var waits = 0;

        for (var round = 1; round <= _maxRounds; round++)
        {
            ReviewParse parsed;
            while (true)
            {
                var (exit, output) = await RunReviewSafelyAsync(ct);
                parsed = Parse(exit, output);
                if (!parsed.RateLimited || waits >= _maxRateLimitWaits)
                {
                    break;
                }

                waits++;
                await _delay(_rateLimitWait, ct);
            }

            if (parsed.Error is not null)
            {
                return new CodeRabbitOutcome(false, true, round, blocking, $"Auditoría CodeRabbit caída: {parsed.Error}");
            }

            blocking = parsed.Findings;
            if (blocking.Count == 0)
            {
                return new CodeRabbitOutcome(true, false, round, [], round == 1
                    ? "CodeRabbit: sin hallazgos críticos ni graves."
                    : $"CodeRabbit: sin hallazgos críticos ni graves tras {round} rondas.");
            }

            if (round < _maxRounds)
            {
                await _fix(blocking, ct);
            }
        }

        return new CodeRabbitOutcome(false, false, _maxRounds, blocking,
            $"CodeRabbit: no convergió en {_maxRounds} rondas; quedan {blocking.Count} hallazgos críticos/graves sin resolver.");
    }

    private async Task<(int Exit, string Out)> RunReviewSafelyAsync(CancellationToken ct)
    {
        try
        {
            return await _review(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return (-1, "CodeRabbit no se pudo ejecutar (¿no está instalado?): " + ex.Message);
        }
    }

    private sealed record ReviewParse(IReadOnlyList<CodeRabbitFinding> Findings, string? Error, bool RateLimited);

    private static ReviewParse Parse(int exit, string output)
    {
        var findings = new List<CodeRabbitFinding>();
        var complete = false;
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!line.StartsWith('{'))
            {
                continue;
            }

            try
            {
                using var doc = JsonDocument.Parse(line);
                var r = doc.RootElement;
                var type = r.TryGetProperty("type", out var t) ? t.GetString() : null;
                if (type == "complete")
                {
                    complete = true;
                }
                else if (type == "finding")
                {
                    var sev = r.TryGetProperty("severity", out var s) ? s.GetString() ?? "" : "";
                    if (sev is "critical" or "major")
                    {
                        findings.Add(new CodeRabbitFinding(
                            sev,
                            r.TryGetProperty("fileName", out var f) ? f.GetString() ?? "" : "",
                            r.TryGetProperty("title", out var ti) ? ti.GetString() ?? "" : ""));
                    }
                }
            }
            catch (JsonException)
            {
            }
        }

        if (complete)
        {
            return new ReviewParse(findings, null, false);
        }

        var lower = output.ToLowerInvariant();
        if (lower.Contains("rate limit") || lower.Contains("too many") || lower.Contains("429") || lower.Contains("límite"))
        {
            return new ReviewParse([], "se alcanzó el límite de revisiones del plan gratis (3 por hora).", true);
        }

        if (lower.Contains("login") || lower.Contains("sign in") || lower.Contains("signed out") || lower.Contains("auth"))
        {
            return new ReviewParse([], "CodeRabbit no tiene sesión iniciada: correr `coderabbit auth login`.", false);
        }

        if (lower.Contains("credit") || lower.Contains("price") || lower.Contains("confirm"))
        {
            return new ReviewParse([], "CodeRabbit pide confirmar un costo/créditos; factory no lo acepta.", false);
        }

        var snippet = output.Trim();
        return new ReviewParse([], $"CodeRabbit no devolvió una revisión completa (exit {exit}): {(snippet.Length > 200 ? snippet[..200] : snippet)}", false);
    }
}
