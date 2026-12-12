namespace Factory.Orchestration.PhaseRunners;

using Factory.Core.Abstractions;
using Factory.Core.Models;
using Factory.Orchestration;
using Microsoft.Extensions.Logging;
using System.Text.Json;

public class PlanPhaseRunner : IPhaseRunner
{
    private readonly IAgent _planAgent;
    private readonly IArtifactStore _artifactStore;
    private readonly ILogger<PlanPhaseRunner> _logger;

    public RunPhase Phase => RunPhase.Plan;

    public PlanPhaseRunner(IAgent planAgent, IArtifactStore artifactStore, ILogger<PlanPhaseRunner> logger)
    {
        _planAgent = planAgent;
        _artifactStore = artifactStore;
        _logger = logger;
    }

    public async Task<PhaseResult> ExecuteAsync(Run run, CancellationToken ct)
    {
        var startTime = DateTime.UtcNow;

        try
        {
            var specContent = await _artifactStore.LoadAsync(run.Id, "spec", "spec.md", ct);
            var criteriaContent = await _artifactStore.LoadAsync(run.Id, "spec", "criteria.json", ct);
            var contextContent = await _artifactStore.LoadAsync(run.Id, "spec", "context.json", ct);

            if (specContent == null || criteriaContent == null || contextContent == null)
            {
                throw new InvalidOperationException("Spec artifacts not found. Run Spec phase first.");
            }

            var context = new Dictionary<string, object>
            {
                ["feature_id"] = run.FeatureId,
                ["run_id"] = run.Id,
                ["spec"] = specContent,
                ["criteria"] = JsonSerializer.Deserialize<JsonElement>(criteriaContent),
                ["context"] = JsonSerializer.Deserialize<JsonElement>(contextContent)
            };

            var prompt = @"You are a Staff Software Architect. Create an implementation plan from the specification.
Decompose into atomic, parallelizable tasks with:
1. plan.md - Narrative plan with architecture decisions
2. tasks.json - Array of tasks with: id, title, type, files[], test_filter, depends_on[], effort
3. traceability.json - Links from each acceptance criterion to task IDs

Each task must be independently buildable and testable. Maximize parallelism.";

            var result = await _planAgent.ExecuteStructuredAsync<PlanAgentOutput>(prompt, context, ct);

            var planPath = await _artifactStore.SaveAsync(run.Id, "plan", "plan.md", result.PlanMarkdown, ct);
            var tasksPath = await _artifactStore.SaveAsync(run.Id, "plan", "tasks.json", JsonSerializer.Serialize(result.Tasks, new JsonSerializerOptions { WriteIndented = true }), ct);
            var traceabilityPath = await _artifactStore.SaveAsync(run.Id, "plan", "traceability.json", JsonSerializer.Serialize(result.Traceability, new JsonSerializerOptions { WriteIndented = true }), ct);

            return new PhaseResult(
                Success: true,
                OutputPath: planPath,
                ErrorMessage: null,
                Duration: DateTime.UtcNow - startTime,
                Artifacts: new Dictionary<string, object>
                {
                    ["plan"] = planPath,
                    ["tasks"] = tasksPath,
                    ["traceability"] = traceabilityPath
                }
            );
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Plan phase failed for run {RunId}", run.Id);
            return new PhaseResult(
                Success: false,
                OutputPath: null,
                ErrorMessage: ex.Message,
                Duration: DateTime.UtcNow - startTime,
                Artifacts: new Dictionary<string, object>()
            );
        }
    }

    private record PlanAgentOutput(string PlanMarkdown, TaskJson[] Tasks, TraceabilityLinkJson[] Traceability);

    private record TaskJson(string Id, string Title, string Type, string[] Files, string TestFilter, string[] DependsOn, string EstimatedEffort, Dictionary<string, object> Context);

    private record TraceabilityLinkJson(string CriterionId, string[] TaskIds);
}