namespace Factory.Orchestration.PhaseRunners;

using Factory.Core.Abstractions;
using Factory.Core.Models;
using Factory.Orchestration;
using Microsoft.Extensions.Logging;
using System.Text.Json;

public class SpecPhaseRunner : IPhaseRunner
{
    private readonly IAgent _specAgent;
    private readonly IArtifactStore _artifactStore;
    private readonly ILogger<SpecPhaseRunner> _logger;

    public RunPhase Phase => RunPhase.Spec;

    public SpecPhaseRunner(IAgent specAgent, IArtifactStore artifactStore, ILogger<SpecPhaseRunner> logger)
    {
        _specAgent = specAgent;
        _artifactStore = artifactStore;
        _logger = logger;
    }

    public async Task<PhaseResult> ExecuteAsync(Run run, CancellationToken ct)
    {
        var startTime = DateTime.UtcNow;

        try
        {
            var context = new Dictionary<string, object>
            {
                ["feature_id"] = run.FeatureId,
                ["run_id"] = run.Id
            };

            var prompt = @"You are a Senior Product Engineer. Create a comprehensive feature specification.
Given the feature ID, research and produce:
1. spec.md - Detailed specification with user stories, acceptance criteria, edge cases
2. criteria.json - Acceptance criteria as EXECUTABLE scripts (not checkboxes)
3. context.json - All relevant context: ADRs, API contracts, schema, existing patterns

Output paths relative to the run directory.";

            var result = await _specAgent.ExecuteStructuredAsync<SpecAgentOutput>(prompt, context, ct);

            var specPath = await _artifactStore.SaveAsync(run.Id, "spec", "spec.md", result.SpecMarkdown, ct);
            var criteriaPath = await _artifactStore.SaveAsync(run.Id, "spec", "criteria.json", JsonSerializer.Serialize(result.Criteria, new JsonSerializerOptions { WriteIndented = true }), ct);
            var contextPath = await _artifactStore.SaveAsync(run.Id, "spec", "context.json", JsonSerializer.Serialize(result.Context, new JsonSerializerOptions { WriteIndented = true }), ct);

            return new PhaseResult(
                Success: true,
                OutputPath: specPath,
                ErrorMessage: null,
                Duration: DateTime.UtcNow - startTime,
                Artifacts: new Dictionary<string, object>
                {
                    ["spec"] = specPath,
                    ["criteria"] = criteriaPath,
                    ["context"] = contextPath
                }
            );
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Spec phase failed for run {RunId}", run.Id);
            return new PhaseResult(
                Success: false,
                OutputPath: null,
                ErrorMessage: ex.Message,
                Duration: DateTime.UtcNow - startTime,
                Artifacts: new Dictionary<string, object>()
            );
        }
    }

    private record SpecAgentOutput(string SpecMarkdown, CriteriaJson Criteria, ContextJson Context);

    private record CriteriaJson(string FeatureId, AcceptanceCriterionJson[] Criteria);

    private record AcceptanceCriterionJson(string Id, string Description, string Script, string Type, int TimeoutSeconds);

    private record ContextJson(Dictionary<string, object> Data);
}