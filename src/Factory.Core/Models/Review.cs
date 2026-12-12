namespace Factory.Core.Models;

public record Review(
    string RunId,
    string FeatureId,
    Finding[] Findings,
    ReviewSummary Summary,
    WorklistItem[] Worklist,
    string AdversarialConsensus,
    string[] Reviewers,
    string[] Skeptics,
    TimeSpan Duration,
    DateTime CompletedAt
);

public record Finding(
    string Id,
    string File,
    int Line,
    Severity Severity,
    Category Category,
    string Title,
    string Evidence,
    string SuggestedFix,
    string? PatternRef,
    AdversarialVerdict AdversarialVerdict
);

public enum Severity
{
    Blocker,
    Concern,
    Nit
}

public enum Category
{
    Architecture,
    Correctness,
    Security,
    Performance,
    Reuse,
    Tests
}

public enum AdversarialVerdict
{
    Confirmed,
    Rejected,
    Disputed,
    Deferred
}

public record ReviewSummary(
    int Blockers,
    int Concerns,
    int Nits,
    int Total
);

public record WorklistItem(
    string FindingId,
    string Assignee,
    Priority Priority
);

public enum Priority
{
    P0,
    P1,
    P2,
    P3
}