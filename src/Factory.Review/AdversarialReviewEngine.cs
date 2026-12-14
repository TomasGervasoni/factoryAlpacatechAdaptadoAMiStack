namespace Factory.Review;

using Factory.Core.Abstractions;
using Factory.Core.Models;
using Factory.Core.Services;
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

        var worklist = GenerateWorklist(severityClassified);

        var summary = new ReviewSummary(
            Blockers: severityClassified.Count(f => f.Severity == Severity.Blocker),
            Concerns: severityClassified.Count(f => f.Severity == Severity.Concern),
            Nits: severityClassified.Count(f => f.Severity == Severity.Nit),
            Total: severityClassified.Length
        );

        var review = new Review(
            RunId: runId,
            FeatureId: featureId,
            Findings: severityClassified,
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
            promptBuilder.AppendLine("--- PAYMENT RULES ---");
            promptBuilder.AppendLine(paymentRules);
            promptBuilder.AppendLine("--- END PAYMENT RULES ---");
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
        promptBuilder.AppendLine(@"Output ONLY valid JSON array of findings with this schema:
[{
  ""id"": ""finding-{category.Key}-{{guid}}"",
  ""file"": ""path/to/file.cs"",
  ""line"": 42,
  ""severity"": ""Blocker|Concern|Nit"",
  ""category"": ""{category.Key}"",
  ""title"": ""Brief title"",
  ""evidence"": ""Specific code evidence"",
  ""suggested_fix"": ""Concrete fix description"",
  ""pattern_ref"": ""patterns/{category.Key}-{{slug}}.md""
}]");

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
}
