namespace Factory.Review;

using Factory.Core.Models;

/// <summary>
/// Deterministic adversarial verification used by --offline mode and CI.
/// It emulates the three skeptics with different strictness instead of calling a model.
/// The goal is to exercise the full reconciliation path without API keys.
/// </summary>
public static class OfflineReview
{
    public static Review Run(
        string runId,
        string featureId,
        IEnumerable<Finding> rawFindings,
        string[]? reviewers = null)
    {
        var start = DateTime.UtcNow;
        var unified = ReviewReconciler.Deduplicate(rawFindings);

        var skepticVerdicts = new Dictionary<string, Dictionary<string, AdversarialVerdict>>(StringComparer.OrdinalIgnoreCase)
        {
            ["nemotron"] = Evaluate(unified, skeptic: "nemotron"),
            ["claude"] = Evaluate(unified, skeptic: "claude"),
            ["codex"] = Evaluate(unified, skeptic: "codex")
        };

        var resolved = unified.Select(finding =>
        {
            var perSkeptic = skepticVerdicts.ToDictionary(
                pair => pair.Key,
                pair => pair.Value[finding.Id],
                StringComparer.OrdinalIgnoreCase);

            var verdict = ReviewReconciler.AggregateVerdict(perSkeptic);
            var severity = finding.Severity;

            if (verdict == AdversarialVerdict.Rejected)
            {
                severity = Severity.Nit;
            }
            else if (verdict == AdversarialVerdict.Disputed && severity == Severity.Blocker)
            {
                severity = Severity.Concern;
            }

            return finding with
            {
                Severity = severity,
                AdversarialVerdict = verdict
            };
        }).ToArray();

        var summary = ReviewReconciler.Summarize(resolved);
        var worklist = ReviewReconciler.BuildWorklist(resolved);

        return new Review(
            RunId: runId,
            FeatureId: featureId,
            Findings: resolved,
            Summary: summary,
            Worklist: worklist,
            AdversarialConsensus: CalculateConsensus(resolved),
            Reviewers: reviewers ?? ["Architecture", "Correctness", "Security", "Performance", "Reuse", "Tests"],
            Skeptics: ["nemotron", "claude", "codex"],
            Duration: DateTime.UtcNow - start,
            CompletedAt: DateTime.UtcNow);
    }

    public static Dictionary<string, AdversarialVerdict> Evaluate(IReadOnlyCollection<Finding> findings, string skeptic)
    {
        var verdicts = new Dictionary<string, AdversarialVerdict>(StringComparer.OrdinalIgnoreCase);

        foreach (var finding in findings)
        {
            verdicts[finding.Id] = EvaluateOne(finding, skeptic);
        }

        return verdicts;
    }

    private static AdversarialVerdict EvaluateOne(Finding finding, string skeptic)
    {
        var hasLocation = !string.IsNullOrWhiteSpace(finding.File) && finding.Line > 0;
        var hasEvidence = !string.IsNullOrWhiteSpace(finding.Evidence) && finding.Evidence.Length >= 12;
        var hasConcreteFix = !string.IsNullOrWhiteSpace(finding.SuggestedFix) && finding.SuggestedFix.Length >= 15;
        var isStyle = finding.Title.Contains("style", StringComparison.OrdinalIgnoreCase)
                      || finding.Title.Contains("naming", StringComparison.OrdinalIgnoreCase)
                      || finding.Title.Contains("typo", StringComparison.OrdinalIgnoreCase);

        if (!hasLocation || !hasEvidence)
        {
            return AdversarialVerdict.Rejected;
        }

        return skeptic.ToLowerInvariant() switch
        {
            "claude" => ClaudeVerdict(finding, hasConcreteFix, isStyle),
            "codex" => hasConcreteFix ? AdversarialVerdict.Confirmed : AdversarialVerdict.Disputed,
            _ => isStyle && finding.Severity == Severity.Blocker
                ? AdversarialVerdict.Disputed
                : AdversarialVerdict.Confirmed
        };
    }

    private static AdversarialVerdict ClaudeVerdict(Finding finding, bool hasConcreteFix, bool isStyle)
    {
        // The lead skeptic is deliberately the strictest: a finding needs a concrete,
        // bounded fix to be confirmed. Severity inflation on style issues is disputed.
        if (isStyle && finding.Severity == Severity.Blocker)
        {
            return AdversarialVerdict.Disputed;
        }

        if (finding.Severity == Severity.Blocker && !LooksLikeHighImpact(finding))
        {
            return AdversarialVerdict.Disputed;
        }

        return hasConcreteFix ? AdversarialVerdict.Confirmed : AdversarialVerdict.Disputed;
    }

    private static bool LooksLikeHighImpact(Finding finding)
    {
        var text = $"{finding.Title} {finding.Evidence}".ToLowerInvariant();
        return new[]
        {
            "auth", "secret", "token", "injection", "tenant", "rls", "data loss",
            "corruption", "afip", "privilege", "bypass", "plaintext", "plain text"
        }.Any(signal => text.Contains(signal, StringComparison.Ordinal));
    }

    private static string CalculateConsensus(IReadOnlyCollection<Finding> findings)
    {
        if (findings.Count == 0)
        {
            return "none";
        }

        var actionable = findings.Where(f => f.AdversarialVerdict != AdversarialVerdict.Rejected).ToArray();
        if (actionable.Length == 0)
        {
            return "high";
        }

        var confirmed = actionable.Count(f => f.AdversarialVerdict == AdversarialVerdict.Confirmed);
        var ratio = (double)confirmed / actionable.Length;
        return ratio switch
        {
            >= 0.8 => "high",
            >= 0.6 => "medium",
            _ => "low"
        };
    }
}
