namespace Factory.Core.Models;

public record LearnResult(
    string RunId,
    string FeatureId,
    Pattern[] Patterns,
    RegressionTest[] RegressionTests,
    AgentsMdUpdate[] AgentsMdUpdates,
    DateTime CompletedAt
);

public record Pattern(
    string Id,
    string Category,
    string Slug,
    string Title,
    string Problem,
    string Solution,
    string CodeExample,
    string[] Tags,
    DateTime CreatedAt
);

public record RegressionTest(
    string Id,
    string FindingId,
    string TestPath,
    string TestCode,
    string Framework
);

public record AgentsMdUpdate(
    string Section,
    string Content,
    UpdateType Type
);

public enum UpdateType
{
    Add,
    Modify,
    Remove
}