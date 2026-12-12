namespace Factory.Core.Models;

public record ShipResult(
    string RunId,
    string FeatureId,
    string PrNumber,
    string PrUrl,
    string QANotesPath,
    string LinearTicketUrl,
    DateTime CompletedAt
);

public record QANotes(
    string FeatureId,
    string PrNumber,
    string[] TestedScenarios,
    string[] KnownLimitations,
    string[] RollbackSteps,
    Dictionary<string, string> EnvironmentInfo,
    DateTime GeneratedAt
);