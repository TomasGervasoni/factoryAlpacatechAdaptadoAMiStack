namespace Factory.Review.Tests;

using Factory.Core.Models;
using Factory.Review;

public class ReviewReconcilerTests
{
    [Fact]
    public void Deduplicate_MergesSameIssueAcrossReviewers()
    {
        var findings = new[]
        {
            Finding("a", "src/Auth/AuthService.cs", 42, Severity.Blocker, Category.Correctness,
                "Refresh token is not rotated on login", "Line 42 reuses the previous refresh token.", "Rotate the refresh token and revoke the old one."),
            Finding("b", "src\\Auth\\AuthService.cs", 43, Severity.Concern, Category.Security,
                "Refresh token replay allows session reuse", "Login returns the same refresh token, enabling replay.", "Rotate the refresh token and revoke the old one.")
        };

        var result = ReviewReconciler.Deduplicate(findings);

        Assert.Single(result);
        Assert.Equal(Category.Security, result[0].Category);
        Assert.Equal(Severity.Blocker, result[0].Severity);
        Assert.Contains("finding-", result[0].Id);
    }

    [Fact]
    public void Deduplicate_KeepsDifferentFilesSeparate()
    {
        var findings = new[]
        {
            Finding("a", "src/Auth/AuthService.cs", 42, Severity.Concern, Category.Correctness,
                "Null check missing", "The user can be null.", "Add a null guard."),
            Finding("b", "src/Auth/JwtProvider.cs", 42, Severity.Concern, Category.Correctness,
                "Null check missing", "The key can be null.", "Add a null guard.")
        };

        var result = ReviewReconciler.Deduplicate(findings);

        Assert.Equal(2, result.Length);
    }

    [Theory]
    [InlineData(Category.Security, "Hardcoded secret in config", Severity.Blocker)]
    [InlineData(Category.Security, "Missing rate limit", Severity.Concern)]
    [InlineData(Category.Tests, "Naming is inconsistent", Severity.Nit)]
    public void ClassifySeverity_EscalatesOnlyHighImpactSignals(Category category, string title, Severity expected)
    {
        var finding = Finding("x", "src/File.cs", 10, Severity.Concern, category, title,
            "Evidence with enough detail.", "Concrete fix.");

        Assert.Equal(expected, ReviewReconciler.ClassifySeverity(finding));
    }

    [Fact]
    public void AggregateVerdict_UsesLeadSkepticOnTie()
    {
        // Tie: 1 Confirmed, 1 Rejected, 1 Disputed - lead skeptic (claude) breaks the tie
        var verdicts = new Dictionary<string, AdversarialVerdict>
        {
            ["nemotron"] = AdversarialVerdict.Confirmed,
            ["claude"] = AdversarialVerdict.Rejected,
            ["codex"] = AdversarialVerdict.Disputed
        };

        var result = ReviewReconciler.AggregateVerdict(verdicts);

        Assert.Equal(AdversarialVerdict.Rejected, result);
    }

    [Fact]
    public void BuildWorklist_ExcludesNitsAndRejectedFindings()
    {
        var findings = new[]
        {
            Finding("a", "src/A.cs", 1, Severity.Blocker, Category.Security, "Auth bypass", "Evidence.", "Fix.", AdversarialVerdict.Confirmed),
            Finding("b", "src/B.cs", 2, Severity.Concern, Category.Performance, "N+1 query", "Evidence.", "Fix.", AdversarialVerdict.Confirmed),
            Finding("c", "src/C.cs", 3, Severity.Nit, Category.Reuse, "Style issue", "Evidence.", "Fix.", AdversarialVerdict.Confirmed),
            Finding("d", "src/D.cs", 4, Severity.Concern, Category.Correctness, "False positive", "Evidence.", "Fix.", AdversarialVerdict.Rejected)
        };

        var worklist = ReviewReconciler.BuildWorklist(findings);

        Assert.Equal(2, worklist.Length);
        Assert.Equal(Priority.P0, worklist[0].Priority);
        Assert.Equal(Priority.P1, worklist[1].Priority);
    }

    [Fact]
    public void OfflineReview_ProducesReviewWithThreeSkepticsAndWorklist()
    {
        var findings = new[]
        {
            Finding("a", "src/Auth/AuthService.cs", 42, Severity.Blocker, Category.Security,
                "Refresh token is not rotated on login", "Line 42 reuses the refresh token, allowing replay.",
                "Rotate the refresh token and revoke the previous one."),
            Finding("b", "src/Auth/AuthService.cs", 43, Severity.Concern, Category.Security,
                "Refresh token replay allows session reuse", "Login returns the same refresh token.", "Rotate the refresh token."),
            Finding("c", "src/Ui/Button.tsx", 8, Severity.Nit, Category.Reuse,
                "Duplicated button styles", "The same classes are repeated in three components.", "Extract a Button component.")
        };

        var review = OfflineReview.Run("run-1", "feat-auth", findings);

        Assert.Equal(2, review.Findings.Length);
        Assert.Equal(3, review.Skeptics.Length);
        Assert.True(review.Summary.Blockers >= 1);
        Assert.NotEmpty(review.Worklist);
        Assert.Contains(review.AdversarialConsensus, new[] { "high", "medium", "low" });
    }

    [Fact]
    public void MergeGate_BlocksOnBlockerVerifyFailureAndOpenConcerns()
    {
        var review = OfflineReview.Run("run-1", "feat-auth",
        [
            Finding("a", "src/Auth/AuthService.cs", 42, Severity.Blocker, Category.Security,
                "Hardcoded secret in AuthService", "Line 42 contains a literal API key.",
                "Move the secret to an environment variable and rotate it."),
            Finding("b", "src/Auth/AuthService.cs", 50, Severity.Concern, Category.Correctness,
                "Null user is not handled", "Line 50 dereferences user without a guard.", "Add a null guard and a regression test.")
        ]);

        var decision = MergeGate.Evaluate(review, verifyPassed: false, qaNotesPresent: false);

        Assert.False(decision.Allowed);
        Assert.True(decision.Reasons.Length >= 3);
    }

    [Fact]
    public void RenderMarkdown_ContainsSummaryAndFindings()
    {
        var review = OfflineReview.Run("run-1", "feat-auth",
        [
            Finding("a", "src/Auth/AuthService.cs", 42, Severity.Blocker, Category.Security,
                "Hardcoded secret in AuthService", "Line 42 contains a literal API key.",
                "Move the secret to an environment variable and rotate it.")
        ]);

        var markdown = ReviewReconciler.RenderMarkdown(review);

        Assert.Contains("Code Review", markdown);
        Assert.Contains("Blockers", markdown);
        Assert.Contains("Hardcoded secret", markdown);
        Assert.Contains("Machine worklist", markdown);
    }

    private static Finding Finding(
        string id,
        string file,
        int line,
        Severity severity,
        Category category,
        string title,
        string evidence,
        string fix,
        AdversarialVerdict verdict = AdversarialVerdict.Deferred) =>
        new(id, file, line, severity, category, title, evidence, fix, null, verdict);
}
