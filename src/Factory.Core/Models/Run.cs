namespace Factory.Core.Models;

public enum RunPhase
{
    Spec,
    Plan,
    Build,
    Review,
    Verify,
    Ship,
    Learn,
    Completed,
    Failed,
    Design
}

public enum RunStatus
{
    Pending,
    Running,
    Completed,
    Failed,
    Cancelled
}

public record Run(
    string Id,
    string FeatureId,
    RunPhase CurrentPhase,
    RunStatus Status,
    DateTime StartedAt,
    DateTime? CompletedAt,
    string? SpecPath,
    string? PlanPath,
    string? ReviewPath,
    string? VerifyPath,
    string? ShipPath,
    string? LearnPath,
    Dictionary<string, object> Metadata,
    string? RepoPath = null
);

public record PhaseResult(
    bool Success,
    string? OutputPath,
    string? ErrorMessage,
    TimeSpan Duration,
    Dictionary<string, object> Artifacts
);