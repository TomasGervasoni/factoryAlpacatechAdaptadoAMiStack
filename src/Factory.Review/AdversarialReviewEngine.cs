namespace Factory.Review;

using Factory.Core.Abstractions;
using Factory.Core.Models;
using Factory.Core.Services;
using Factory.Review.Audit;
using Microsoft.Extensions.Logging;
using System.Text.Json;

public class AdversarialReviewEngine
{
    private readonly IModelRouter _modelRouter;
    private readonly IArtifactStore _artifactStore;
    private readonly IPolicyEngine _policyEngine;
    private readonly ILogger<AdversarialReviewEngine> _logger;
    private readonly string[] _reviewerModels;
    private readonly string[] _skepticModels;
    private readonly PromptLibrary _prompts;

    public AdversarialReviewEngine(
        IModelRouter modelRouter,
        IArtifactStore artifactStore,
        IPolicyEngine policyEngine,
        ILogger<AdversarialReviewEngine> logger,
        PromptLibrary prompts,
        string[]? reviewerModels = null,
        string[]? skepticModels = null)
    {
        _modelRouter = modelRouter;
        _artifactStore = artifactStore;
        _policyEngine = policyEngine;
        _logger = logger;
        _prompts = prompts;
        _reviewerModels = reviewerModels ?? new[] { "nemotron" };
        _skepticModels = skepticModels ?? new[] { "nemotron", "claude", "gpt4o" };
    }

    public async Task<Review> ExecuteAsync(string runId, string featureId, CancellationToken ct = default)
    {
        var startTime = DateTime.UtcNow;

        var diff = await GetDiffAsync(runId, ct);
        var spec = await _artifactStore.LoadAsync(runId, "spec", "spec.md", ct) ?? "";
        var plan = await _artifactStore.LoadAsync(runId, "plan", "plan.md", ct) ?? "";
        var context = await _artifactStore.LoadAsync(runId, "spec", "context.json", ct) ?? "{}";

        if (string.IsNullOrWhiteSpace(diff))
        {
            throw new InvalidOperationException("No diff found for review");
        }

        // Load payment rules if spec mentions payments
        var paymentRules = "";
        if (RuleSelector.MentionsPayments(spec))
        {
            paymentRules = _prompts.Load("reglas/pagos-mercadopago.md");
        }

        // Seguridad y lógica de negocio se revisan en todo ticket.
        paymentRules = string.Join("\n\n---\n\n", new[] { paymentRules, _prompts.Load("reglas/seguridad-web.md"), _prompts.Load("reglas/negocio-y-calidad.md") }.Where(r => !string.IsNullOrWhiteSpace(r)));

        var allFindings = new List<Finding>();

        var reviewerTasks = ReviewerCategories.Select(category =>
            RunReviewerAsync(category, diff, spec, plan, context, paymentRules, ct)).ToArray();

        var reviewerResults = await global::System.Threading.Tasks.Task.WhenAll(reviewerTasks);
        foreach (var findings in reviewerResults)
        {
            allFindings.AddRange(findings);
        }

        var unifiedFindings = DeduplicateFindings(allFindings);

        var adversarialVerdicts = await RunAdversarialVerificationAsync(unifiedFindings, diff, spec, plan, ct);

        var finalFindings = unifiedFindings.Zip(adversarialVerdicts, (f, v) => f with { AdversarialVerdict = v }).ToArray();

        var severityClassified = ClassifySeverity(finalFindings);

        // Run design audit if design phase exists and was generated/approved
        var designFindings = await RunDesignAuditAsync(runId, spec, ct);
        var combinedFindings = severityClassified.Concat(designFindings).ToArray();

        var worklist = GenerateWorklist(combinedFindings);

        var summary = new ReviewSummary(
            Blockers: combinedFindings.Count(f => f.Severity == Severity.Blocker),
            Concerns: combinedFindings.Count(f => f.Severity == Severity.Concern),
            Nits: combinedFindings.Count(f => f.Severity == Severity.Nit),
            Total: combinedFindings.Length
        );

        var review = new Review(
            RunId: runId,
            FeatureId: featureId,
            Findings: combinedFindings,
            Summary: summary,
            Worklist: worklist,
            AdversarialConsensus: CalculateConsensus(adversarialVerdicts),
            Reviewers: ReviewerCategories.Select(c => c.Name).ToArray(),
            Skeptics: _skepticModels,
            Duration: DateTime.UtcNow - startTime,
            CompletedAt: DateTime.UtcNow
        );

        return review;
    }

    private async Task<string> GetDiffAsync(string runId, CancellationToken ct)
    {
        var buildResult = await _artifactStore.LoadAsync(runId, "build", "git_diff.patch", ct);
        return buildResult ?? "";
    }

    private static readonly ReviewerCategory[] ReviewerCategories = new[]
    {
        new ReviewerCategory("Architecture/Coherence", "architecture", @"You are a Staff Architect reviewing for architectural coherence.
Check: ADR compliance, modularity, coupling, naming conventions, pattern consistency, layer violations.
Output: findings_arch.json"),
        new ReviewerCategory("Correctness & Bugs", "correctness", @"You are a Senior Engineer reviewing for logic errors.
Check: Null handling, edge cases, race conditions, off-by-one, boundary conditions, state mutations.
Output: findings_correct.json"),
        new ReviewerCategory("Security", "security", @"You are a Security Engineer reviewing for vulnerabilities.
Check: OWASP Top 10, secrets exposure, authz/authN bypass, SQLi, XSS, CSRF, RLS leaks, crypto misuse.
Output: findings_sec.json"),
        new ReviewerCategory("Performance", "performance", @"You are a Performance Engineer reviewing for bottlenecks.
Check: N+1 queries, allocations in hot paths, async misuse, missing caching, DB index gaps, memory leaks.
Output: findings_perf.json"),
        new ReviewerCategory("Reuse/Duplication", "reuse", @"You are a Principal Engineer reviewing for DRY violations.
Check: Copy-paste, existing helpers, libraries in repo, pattern reuse, NIH syndrome.
Output: findings_reuse.json"),
        new ReviewerCategory("Tests", "tests", @"You are a QA Lead reviewing test quality.
Check: Coverage gaps, flaky tests, missing edge cases, contract tests, mutation score, test pyramid.
Output: findings_test.json")
    };

    private record ReviewerCategory(string Name, string Key, string Prompt);

    private async Task<Finding[]> RunReviewerAsync(ReviewerCategory category, string diff, string spec, string plan, string context, string paymentRules, CancellationToken ct)
    {
        var model = _reviewerModels[0];
        var promptBuilder = new System.Text.StringBuilder();
        promptBuilder.AppendLine(category.Prompt);
        promptBuilder.AppendLine();

        if (!string.IsNullOrWhiteSpace(paymentRules))
        {
            promptBuilder.AppendLine("--- PROJECT RULES (payments, security, business logic) ---");
            promptBuilder.AppendLine(paymentRules);
            promptBuilder.AppendLine("--- END PROJECT RULES ---");
            promptBuilder.AppendLine();
        }

        promptBuilder.AppendLine($"Feature Spec:\n{spec[..Math.Min(3000, spec.Length)]}");
        promptBuilder.AppendLine();
        promptBuilder.AppendLine($"Plan:\n{plan[..Math.Min(2000, plan.Length)]}");
        promptBuilder.AppendLine();
        promptBuilder.AppendLine($"Context:\n{context[..Math.Min(2000, context.Length)]}");
        promptBuilder.AppendLine();
        promptBuilder.AppendLine($"Diff to review:\n{diff[..Math.Min(10000, diff.Length)]}");
        promptBuilder.AppendLine();

        // Build JSON schema with proper escaping
        var schema = "Output ONLY valid JSON array of findings with this schema:\n" +
            "[\n" +
            "  {\n" +
            $"    \"id\": \"finding-{category.Key}-{{guid}}\",\n" +
            "    \"file\": \"path/to/file.cs\",\n" +
            "    \"line\": 42,\n" +
            "    \"severity\": \"Blocker|Concern|Nit\",\n" +
            $"    \"category\": \"{category.Key}\",\n" +
            "    \"title\": \"Brief title\",\n" +
            "    \"evidence\": \"Specific code evidence\",\n" +
            "    \"suggested_fix\": \"Concrete fix description\",\n" +
            $"    \"pattern_ref\": \"patterns/{category.Key}-{{slug}}.md\"\n" +
            "  }\n" +
            "]";
        promptBuilder.AppendLine(schema);

        var prompt = promptBuilder.ToString();

        try
        {
            var response = await _modelRouter.CompleteAsync(model, "You are an expert code reviewer. Be thorough, precise, and evidence-based.", prompt, ct);
            var jsonStart = response.IndexOf('[');
            var jsonEnd = response.LastIndexOf(']') + 1;
            if (jsonStart >= 0 && jsonEnd > jsonStart)
            {
                var json = response.Substring(jsonStart, jsonEnd - jsonStart);
                return JsonSerializer.Deserialize<Finding[]>(json) ?? [];
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Reviewer {Category} failed", category.Name);
        }

        return [];
    }

    private Finding[] DeduplicateFindings(IEnumerable<Finding> findings)
    {
        return findings
            .GroupBy(f => (f.File, f.Line, f.Category, f.Title))
            .Select(g => g.First())
            .ToArray();
    }

    private async Task<AdversarialVerdict[]> RunAdversarialVerificationAsync(Finding[] findings, string diff, string spec, string plan, CancellationToken ct)
    {
        if (findings.Length == 0) return [];

        var tasks = _skepticModels.Select(model => RunSkepticAsync(model, findings, diff, spec, plan, ct)).ToArray();
        var allVerdicts = await global::System.Threading.Tasks.Task.WhenAll(tasks);

        return findings.Select((_, i) =>
        {
            var verdicts = allVerdicts.Select(v => v[i]).ToArray();
            var confirmed = verdicts.Count(v => v == AdversarialVerdict.Confirmed);
            var rejected = verdicts.Count(v => v == AdversarialVerdict.Rejected);
            var disputed = verdicts.Count(v => v == AdversarialVerdict.Disputed);

            if (rejected > confirmed) return AdversarialVerdict.Rejected;
            if (disputed > 0) return AdversarialVerdict.Disputed;
            return AdversarialVerdict.Confirmed;
        }).ToArray();
    }

    private async Task<AdversarialVerdict[]> RunSkepticAsync(string model, Finding[] findings, string diff, string spec, string plan, CancellationToken ct)
    {
        var prompt = $@"You are a skeptical reviewer. For EACH finding below, argue FOR or AGAINST its validity.
Is it a real issue? False positive? Wrong severity? Be specific.

Findings:
{JsonSerializer.Serialize(findings, new JsonSerializerOptions { WriteIndented = true })}

Diff context:
{diff[..Math.Min(5000, diff.Length)]}

Output ONLY a valid JSON array of verdicts, one per finding, for example: [""Confirmed"", ""Rejected"", ""Disputed""].";

        try
        {
            var response = await _modelRouter.CompleteAsync(model, "You are a skeptical senior engineer. Challenge assumptions. Demand evidence.", prompt, ct);
            var jsonStart = response.IndexOf('[');
            var jsonEnd = response.LastIndexOf(']') + 1;
            if (jsonStart >= 0 && jsonEnd > jsonStart)
            {
                var json = response.Substring(jsonStart, jsonEnd - jsonStart);
                return JsonSerializer.Deserialize<AdversarialVerdict[]>(json) ?? findings.Select(_ => AdversarialVerdict.Confirmed).ToArray();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Skeptic {Model} failed", model);
        }

        return findings.Select(_ => AdversarialVerdict.Confirmed).ToArray();
    }

    private Finding[] ClassifySeverity(Finding[] findings)
    {
        return findings.Select(f =>
        {
            var severity = f.Severity;
            if (f.AdversarialVerdict == AdversarialVerdict.Rejected)
                severity = Severity.Nit;
            else if (f.AdversarialVerdict == AdversarialVerdict.Disputed && severity == Severity.Blocker)
                severity = Severity.Concern;

            return f with { Severity = severity };
        }).ToArray();
    }

    private async Task<Finding[]> RunDesignAuditAsync(string runId, string spec, CancellationToken ct)
    {
        // Check if design phase exists and has generated/approved status
        var manifestJson = await _artifactStore.LoadAsync(runId, "design", "manifest.json", ct);
        if (string.IsNullOrWhiteSpace(manifestJson))
        {
            return [];
        }

        DesignManifest? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<DesignManifest>(manifestJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (manifest == null || (manifest.Status != "generated" && manifest.Status != "approved"))
            {
                return [];
            }
        }
        catch
        {
            return [];
        }

        // Build material from design artifacts (HTML/CSS/JS + approved screens)
        var material = await BuildDesignMaterialAsync(runId, manifest, ct);
        if (string.IsNullOrWhiteSpace(material))
        {
            return [];
        }

        // Define design auditors
        var designAuditors = new List<AuditorSpec>
        {
            new("impeccable", "skills/impeccable/auditor.md"),
            new("taste-skill", "skills/taste-skill/auditor.md"),
            new("ui-ux-pro-max", "skills/ui-ux-pro-max/auditor.md"),
            new("referencias", "skills/referencias/auditor.md"),
        };

        // Check for movimiento auditor
        var movimientoPrompt = _prompts.Load("skills/movimiento/auditor.md");
        if (!string.IsNullOrWhiteSpace(movimientoPrompt))
        {
            designAuditors.Add(new AuditorSpec("movimiento", "skills/movimiento/auditor.md"));
        }

        // Add payment auditor if spec mentions payments
        if (RuleSelector.MentionsPayments(spec))
        {
            designAuditors.Add(new AuditorSpec("pagos", "reglas/pagos-auditor.md"));
        }

        // Create audit panel
        var auditPanel = new Factory.Core.Services.AuditPanel(
            _modelRouter,
            _prompts,
            maxParallel: 3,
            offline: false);

        // Run audit
        var auditReport = await auditPanel.RunAsync(designAuditors, material, ct);

        // Convert audit findings to review findings
        return ConvertAuditFindingsToReviewFindings(auditReport.Findings);
    }

    private async Task<string> BuildDesignMaterialAsync(string runId, DesignManifest manifest, CancellationToken ct)
    {
        var materialParts = new List<string>();

        // Add spec context
        var spec = await _artifactStore.LoadAsync(runId, "spec", "spec.md", ct);
        if (!string.IsNullOrWhiteSpace(spec))
        {
            materialParts.Add($"=== SPEC ===\n{spec[..Math.Min(5000, spec.Length)]}");
        }

        // Add design screens (HTML)
        foreach (var screen in manifest.Screens)
        {
            var screenContent = await _artifactStore.LoadAsync(runId, "design", screen, ct);
            if (!string.IsNullOrWhiteSpace(screenContent))
            {
                materialParts.Add($"=== SCREEN: {screen} ===\n{screenContent[..Math.Min(10000, screenContent.Length)]}");
            }
        }

        // Add stitch prompt if available
        var stitchPrompt = await _artifactStore.LoadAsync(runId, "design", "stitch-prompt.md", ct);
        if (!string.IsNullOrWhiteSpace(stitchPrompt))
        {
            materialParts.Add($"=== STITCH PROMPT ===\n{stitchPrompt[..Math.Min(5000, stitchPrompt.Length)]}");
        }

        return string.Join("\n\n", materialParts);
    }

    private Finding[] ConvertAuditFindingsToReviewFindings(IReadOnlyList<AuditFinding> auditFindings)
    {
        var findings = new List<Finding>();

        foreach (var af in auditFindings)
        {
            var severity = MapGravedadToSeverity(af.Gravedad);
            var category = MapAuditorToCategory(af.Auditor);

            var finding = new Finding(
                Id: $"finding-design-{af.Auditor}-{Guid.NewGuid():N}",
                File: "design/screens",
                Line: 0,
                Severity: severity,
                Category: category,
                Title: af.Regla,
                Evidence: af.Evidencia,
                SuggestedFix: af.Arreglo,
                PatternRef: $"patterns/design-{af.Auditor}-{af.Regla.ToLowerInvariant().Replace(" ", "-")}.md",
                AdversarialVerdict: AdversarialVerdict.Confirmed);

            findings.Add(finding);
        }

        return findings.ToArray();
    }

    private static Severity MapGravedadToSeverity(string gravedad)
    {
        return gravedad.ToLowerInvariant() switch
        {
            "grave" => Severity.Blocker,
            "media" => Severity.Concern,
            "leve" => Severity.Nit,
            _ => Severity.Concern
        };
    }

    private static Category MapAuditorToCategory(string auditor)
    {
        return auditor.ToLowerInvariant() switch
        {
            "impeccable" => Category.Architecture,
            "taste-skill" => Category.Architecture,
            "ui-ux-pro-max" => Category.Architecture,
            "movimiento" => Category.Performance,
            "referencias" => Category.Reuse,
            "pagos" => Category.Security,
            _ => Category.Correctness
        };
    }

    private WorklistItem[] GenerateWorklist(Finding[] findings)
    {
        return findings
            .Where(f => f.Severity == Severity.Blocker || f.Severity == Severity.Concern)
            .OrderByDescending(f => f.Severity)
            .Select(f => new WorklistItem(
                FindingId: f.Id,
                Assignee: "fixer-agent",
                Priority: f.Severity == Severity.Blocker ? Priority.P0 : Priority.P1))
            .ToArray();
    }

    private string CalculateConsensus(AdversarialVerdict[] verdicts)
    {
        if (verdicts.Length == 0) return "none";
        var confirmed = verdicts.Count(v => v == AdversarialVerdict.Confirmed);
        var ratio = (double)confirmed / verdicts.Length;
        return ratio switch
        {
            >= 0.8 => "high",
            >= 0.6 => "medium",
            _ => "low"
        };
    }

    private sealed class DesignManifest
    {
        public string Status { get; set; } = "";
        public string[] Screens { get; set; } = [];
        public string[] Images { get; set; } = [];
        public string? Error { get; set; }
    }
}
