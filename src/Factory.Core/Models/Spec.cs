namespace Factory.Core.Models;

public record Spec(
    string FeatureId,
    string Title,
    string Description,
    string[] AcceptanceCriteria,
    Dictionary<string, object> Context,
    Dictionary<string, string> Constraints,
    DateTime CreatedAt,
    string CreatedBy
);

public record AcceptanceCriterion(
    string Id,
    string Description,
    string Script,
    CriterionType Type,
    int TimeoutSeconds,
    Dictionary<string, string> Environment
);

public enum CriterionType
{
    Unit,
    Integration,
    Performance,
    Security,
    Contract,
    E2E
}