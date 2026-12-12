namespace Factory.Review;

using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Factory.Core.Models;

/// <summary>
/// Deterministic reconciliation of reviewer findings. This component is intentionally pure:
/// it receives findings, deduplicates them, classifies severity and produces a worklist.
/// It does not call models. The adversarial engine feeds it the raw reviewer output.
/// </summary>
public static partial class ReviewReconciler
{
    private static readonly string[] StopWords =
    [
        "the", "a", "an", "is", "are", "was", "were", "be", "been", "being",
        "to", "of", "in", "on", "for", "with", "and", "or", "not", "no",
        "this", "that", "it", "as", "at", "by", "from", "when", "should",
        "could", "would", "must", "may", "might", "can", "do", "does"
    ];

    public static Finding[] Deduplicate(IEnumerable<Finding> findings)
    {
        var ordered = findings
            .Where(f => !string.IsNullOrWhiteSpace(f.Title) && !string.IsNullOrWhiteSpace(f.File))
            .OrderBy(f => f.File, StringComparer.OrdinalIgnoreCase)
            .ThenBy(f => f.Line)
            .ToArray();

        var reconciled = new List<Finding>(ordered.Length);

        foreach (var finding in ordered)
        {
            var existingIndex = reconciled.FindIndex(existing => IsSameIssue(existing, finding));
            if (existingIndex < 0)
            {
                reconciled.Add(finding with
                {
                    Id = StableId(finding),
                    Severity = ClassifySeverity(finding),
                    AdversarialVerdict = AdversarialVerdict.Deferred
                });
                continue;
            }

            reconciled[existingIndex] = Merge(reconciled[existingIndex], finding);
        }

        return reconciled
            .OrderBy(f => (int)f.Severity)
            .ThenBy(f => f.File, StringComparer.OrdinalIgnoreCase)
            .ThenBy(f => f.Line)
            .ToArray();
    }

    public static Severity ClassifySeverity(Finding finding)
    {
        var text = $"{finding.Title} {finding.Evidence} {finding.SuggestedFix}".ToLowerInvariant();

        if (finding.Category == Category.Security && ContainsAny(text,
                "secret", "plaintext password", "plain-text password", "auth bypass",
                "sql injection", "sqli", "tenant leak", "rls", "remote code", "command injection",
                "refresh token replay", "privilege escalation", "hardcoded credential"))
        {
            return Severity.Blocker;
        }

        if (ContainsAny(text, "data loss", "data corruption", "drop table", "afip invalid", "cae invalid"))
        {
            return Severity.Blocker;
        }

        if (ContainsAny(text, "style", "naming", "typo", "formatting", "whitespace", "comment", "documentation"))
        {
            return finding.Severity == Severity.Blocker ? Severity.Concern : Severity.Nit;
        }

        return finding.Severity;
    }

    /// <summary>
    /// Aggregates one verdict per skeptic. When skeptics disagree, the lead skeptic
    /// (Claude by convention) breaks the tie. Missing lead verdicts fall back to majority.
    /// </summary>
    public static AdversarialVerdict AggregateVerdict(
        IReadOnlyDictionary<string, AdversarialVerdict> verdicts,
        string leadSkeptic = "claude")
    {
        if (verdicts.Count == 0)
        {
            return AdversarialVerdict.Disputed;
        }

        var confirmed = verdicts.Values.Count(v => v == AdversarialVerdict.Confirmed);
        var rejected = verdicts.Values.Count(v => v == AdversarialVerdict.Rejected);
        var disputed = verdicts.Values.Count(v => v == AdversarialVerdict.Disputed);

        if (confirmed == rejected && confirmed > 0 || disputed > 0 && confirmed == rejected)
        {
            return verdicts.TryGetValue(leadSkeptic, out var lead) ? lead : AdversarialVerdict.Disputed;
        }

        if (rejected > confirmed)
        {
            return AdversarialVerdict.Rejected;
        }

        if (confirmed > rejected)
        {
            return AdversarialVerdict.Confirmed;
        }

        return AdversarialVerdict.Disputed;
    }

    public static WorklistItem[] BuildWorklist(IEnumerable<Finding> findings)
    {
        return findings
            .Where(f => f.AdversarialVerdict is AdversarialVerdict.Confirmed or AdversarialVerdict.Deferred)
            .Where(f => f.Severity is Severity.Blocker or Severity.Concern)
            .OrderBy(f => (int)f.Severity)
            .ThenBy(f => f.File, StringComparer.OrdinalIgnoreCase)
            .ThenBy(f => f.Line)
            .Select(f => new WorklistItem(
                FindingId: f.Id,
                Assignee: "fixer-agent",
                Priority: f.Severity == Severity.Blocker ? Priority.P0 : Priority.P1))
            .ToArray();
    }

    public static ReviewSummary Summarize(IEnumerable<Finding> findings, bool includeRejected = false)
    {
        var actionable = findings
            .Where(f => includeRejected || f.AdversarialVerdict != AdversarialVerdict.Rejected)
            .ToArray();

        return new ReviewSummary(
            Blockers: actionable.Count(f => f.Severity == Severity.Blocker),
            Concerns: actionable.Count(f => f.Severity == Severity.Concern),
            Nits: actionable.Count(f => f.Severity == Severity.Nit),
            Total: actionable.Length);
    }

    public static string RenderMarkdown(Review review)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Code Review — {review.FeatureId}");
        sb.AppendLine();
        sb.AppendLine($"- **Run**: `{review.RunId}`");
        sb.AppendLine($"- **Completed**: {review.CompletedAt:yyyy-MM-dd HH:mm} UTC");
        sb.AppendLine($"- **Adversarial consensus**: `{review.AdversarialConsensus}`");
        sb.AppendLine($"- **Reviewers**: {string.Join(", ", review.Reviewers)}");
        sb.AppendLine($"- **Skeptics**: {string.Join(", ", review.Skeptics)}");
        sb.AppendLine();
        sb.AppendLine("## Summary");
        sb.AppendLine();
        sb.AppendLine("| Severity | Count |");
        sb.AppendLine("|---|---:|");
        sb.AppendLine($"| Blocker | {review.Summary.Blockers} |");
        sb.AppendLine($"| Concern | {review.Summary.Concerns} |");
        sb.AppendLine($"| Nit | {review.Summary.Nits} |");
        sb.AppendLine($"| **Total** | **{review.Summary.Total}** |");
        sb.AppendLine();

        AppendSection(sb, "Blockers", review.Findings.Where(f => f.Severity == Severity.Blocker), review);
        AppendSection(sb, "Concerns", review.Findings.Where(f => f.Severity == Severity.Concern), review);
        AppendSection(sb, "Nits", review.Findings.Where(f => f.Severity == Severity.Nit), review);

        sb.AppendLine("## Machine worklist");
        sb.AppendLine();
        if (review.Worklist.Length == 0)
        {
            sb.AppendLine("_No actionable items._");
        }
        else
        {
            sb.AppendLine("| Finding | Assignee | Priority |");
            sb.AppendLine("|---|---|---|");
            foreach (var item in review.Worklist)
            {
                sb.AppendLine($"| `{item.FindingId}` | {item.Assignee} | {item.Priority} |");
            }
        }

        return sb.ToString();
    }

    private static void AppendSection(StringBuilder sb, string title, IEnumerable<Finding> findings, Review review)
    {
        var items = findings.ToArray();
        if (items.Length == 0)
        {
            return;
        }

        sb.AppendLine($"## {title}");
        sb.AppendLine();

        foreach (var finding in items)
        {
            var verdict = finding.AdversarialVerdict.ToString().ToLowerInvariant();
            sb.AppendLine($"### [{finding.Category}] {finding.Title}");
            sb.AppendLine();
            sb.AppendLine($"- **Location**: `{finding.File}:{finding.Line}`");
            sb.AppendLine($"- **Finding**: `{finding.Id}`");
            sb.AppendLine($"- **Adversarial verdict**: `{verdict}`");
            if (!string.IsNullOrWhiteSpace(finding.PatternRef))
            {
                sb.AppendLine($"- **Pattern**: `{finding.PatternRef}`");
            }
            sb.AppendLine();
            sb.AppendLine($"**Evidence**");
            sb.AppendLine();
            sb.AppendLine(finding.Evidence);
            sb.AppendLine();
            sb.AppendLine($"**Suggested fix**");
            sb.AppendLine();
            sb.AppendLine(finding.SuggestedFix);
            sb.AppendLine();
        }
    }

    private static Finding Merge(Finding current, Finding incoming)
    {
        var evidence = current.Evidence;
        if (!string.IsNullOrWhiteSpace(incoming.Evidence) &&
            !evidence.Contains(incoming.Evidence, StringComparison.OrdinalIgnoreCase))
        {
            evidence = $"{evidence} | {incoming.Evidence}";
        }

        return current with
        {
            Severity = (Severity)Math.Min((int)current.Severity, (int)incoming.Severity),
            Category = HigherPriorityCategory(current.Category, incoming.Category),
            Evidence = evidence,
            SuggestedFix = string.IsNullOrWhiteSpace(current.SuggestedFix) ? incoming.SuggestedFix : current.SuggestedFix,
            PatternRef = current.PatternRef ?? incoming.PatternRef,
            Line = current.Line == 0 ? incoming.Line : current.Line,
            AdversarialVerdict = AdversarialVerdict.Deferred
        };
    }

    private static bool IsSameIssue(Finding left, Finding right)
    {
        if (!NormalizePath(left.File).Equals(NormalizePath(right.File), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var lineClose = left.Line > 0 && right.Line > 0 && Math.Abs(left.Line - right.Line) <= 2;
        var titleClose = Similarity(left.Title, right.Title) >= 0.55;
        var evidenceClose = Similarity(left.Evidence, right.Evidence) >= 0.55;

        // For security findings on nearby lines, also check for shared key terms
        var securityKeyTerms = new[] { "secret", "token", "auth", "credential", "password", "key", "injection", "bypass", "tenant", "rls" };
        var hasSharedSecurityTerms = (left.Category == Category.Security || right.Category == Category.Security) &&
            lineClose && HasSharedKeyTerms(left.Title + " " + left.Evidence, right.Title + " " + right.Evidence, securityKeyTerms);

        return lineClose && (titleClose || evidenceClose) || titleClose && left.Category == right.Category || hasSharedSecurityTerms;
    }

    private static Category HigherPriorityCategory(Category left, Category right)
    {
        return CategoryPriority(left) >= CategoryPriority(right) ? left : right;
    }

    private static int CategoryPriority(Category category) => category switch
    {
        Category.Security => 5,
        Category.Correctness => 4,
        Category.Architecture => 3,
        Category.Performance => 2,
        Category.Tests => 1,
        _ => 0
    };

    private static string StableId(Finding finding)
    {
        var raw = $"{NormalizePath(finding.File)}|{finding.Line}|{NormalizeTitle(finding.Title)}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return $"finding-{Convert.ToHexString(hash)[..10].ToLowerInvariant()}";
    }

    private static string NormalizePath(string path) => path.Replace('\\', '/').Trim().ToLowerInvariant();

    private static string NormalizeTitle(string title)
    {
        var tokens = TokenRegex().Matches(title.ToLowerInvariant())
            .Select(m => m.Value)
            .Where(token => token.Length > 2 && !StopWords.Contains(token));
        return string.Join(' ', tokens);
    }

    private static double Similarity(string left, string right)
    {
        var leftTokens = NormalizeTitle(left).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        var rightTokens = NormalizeTitle(right).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        if (leftTokens.Count == 0 || rightTokens.Count == 0)
        {
            return 0;
        }

        var intersection = leftTokens.Intersect(rightTokens).Count();
        var union = leftTokens.Union(rightTokens).Count();
        return (double)intersection / union;
    }

    private static bool HasSharedKeyTerms(string left, string right, string[] keyTerms)
    {
        var leftLower = left.ToLowerInvariant();
        var rightLower = right.ToLowerInvariant();
        return keyTerms.Any(term => leftLower.Contains(term, StringComparison.OrdinalIgnoreCase) && rightLower.Contains(term, StringComparison.OrdinalIgnoreCase));
    }

    private static bool ContainsAny(string text, params string[] needles) =>
        needles.Any(needle => text.Contains(needle, StringComparison.OrdinalIgnoreCase));

    [GeneratedRegex("[a-z0-9]+")]
    private static partial Regex TokenRegex();
}

public static class MergeGate
{
    public static GateDecision Evaluate(
        Review review,
        bool verifyPassed,
        bool qaNotesPresent,
        IReadOnlySet<string>? acceptedConcernIds = null)
    {
        var reasons = new List<string>();

        if (review.Summary.Blockers > 0)
        {
            reasons.Add($"{review.Summary.Blockers} blocker(s) must be fixed");
        }

        if (!verifyPassed)
        {
            reasons.Add("verify did not pass all acceptance criteria");
        }

        if (!qaNotesPresent)
        {
            reasons.Add("QA notes are missing");
        }

        var openConcerns = review.Findings
            .Where(f => f.Severity == Severity.Concern)
            .Where(f => f.AdversarialVerdict != AdversarialVerdict.Rejected)
            .Where(f => acceptedConcernIds is null || !acceptedConcernIds.Contains(f.Id))
            .ToArray();

        if (openConcerns.Length > 0)
        {
            reasons.Add($"{openConcerns.Length} concern(s) are unresolved and not explicitly accepted");
        }

        return new GateDecision(reasons.Count == 0, reasons.ToArray());
    }
}

public record GateDecision(bool Allowed, string[] Reasons);
