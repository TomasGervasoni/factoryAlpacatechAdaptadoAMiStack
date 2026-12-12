namespace Factory.Core.Models;

public record Plan(
    string FeatureId,
    string SpecId,
    WorkTask[] Tasks,
    TraceabilityLink[] Traceability,
    DateTime CreatedAt,
    string CreatedBy
);

public record WorkTask(
    string Id,
    string Title,
    TaskType Type,
    string[] Files,
    string TestFilter,
    string[] DependsOn,
    EffortLevel EstimatedEffort,
    Dictionary<string, object> Context
);

public enum TaskType
{
    Implementation,
    Test,
    Refactor,
    Documentation,
    Configuration
}

public enum EffortLevel
{
    XS,
    S,
    M,
    L,
    XL
}

public record TraceabilityLink(
    string CriterionId,
    string[] TaskIds
);