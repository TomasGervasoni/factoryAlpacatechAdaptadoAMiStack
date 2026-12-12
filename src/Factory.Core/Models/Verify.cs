namespace Factory.Core.Models;

public record VerifyResult(
    string RunId,
    string FeatureId,
    CriterionResult[] Results,
    Gap[] Gaps,
    bool AllPassed,
    TimeSpan Duration,
    DateTime CompletedAt
);

public record CriterionResult(
    string CriterionId,
    bool Passed,
    string Output,
    string? Error,
    TimeSpan Duration
);

public record Gap(
    string CriterionId,
    string Description,
    string SuggestedAction
);