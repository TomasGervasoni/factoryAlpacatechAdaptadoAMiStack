namespace Factory.Orchestration;

using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Core.Models;
using Factory.Core.Services;
using Microsoft.Extensions.Logging;

public class PipelineEngine
{
    private readonly IStateStore _stateStore;
    private readonly IArtifactStore _artifactStore;
    private readonly IPolicyEngine _policyEngine;
    private readonly IModelRouter _modelRouter;
    private readonly ILogger<PipelineEngine> _logger;
    private readonly IPhaseRunner[] _phaseRunners;
    private readonly RepoContext _repoContext;

    public PipelineEngine(
        IStateStore stateStore,
        IArtifactStore artifactStore,
        IPolicyEngine policyEngine,
        IModelRouter modelRouter,
        ILogger<PipelineEngine> logger,
        IEnumerable<IPhaseRunner> phaseRunners,
        RepoContext repoContext)
    {
        _stateStore = stateStore;
        _artifactStore = artifactStore;
        _policyEngine = policyEngine;
        _modelRouter = modelRouter;
        _logger = logger;
        _phaseRunners = phaseRunners.OrderBy(r => r.Phase).ToArray();
        _repoContext = repoContext;
    }

    public async Task<Run> ExecuteAsync(string featureId, RunPhase startPhase = RunPhase.Spec, RunPhase? endPhase = null, CancellationToken ct = default)
    {
        var run = await _stateStore.CreateRunAsync(featureId, _repoContext.RepoPath, ct);
        _logger.LogInformation("Started run {RunId} for feature {FeatureId}", run.Id, featureId);

        try
        {
            run = run with { Status = RunStatus.Running };
            await _stateStore.UpdateRunAsync(run, ct);

            var phasesToRun = _phaseRunners
                .Where(r => r.Phase >= startPhase && (!endPhase.HasValue || r.Phase <= endPhase.Value))
                .ToArray();

            foreach (var runner in phasesToRun)
            {
                _logger.LogInformation("Executing phase {Phase} for run {RunId}", runner.Phase, run.Id);

                if (!await _policyEngine.IsAllowedAsync("orchestrator", "execute_phase", new { run.Id, Phase = runner.Phase }, ct))
                {
                    throw new UnauthorizedAccessException($"Policy denied execution of phase {runner.Phase}");
                }

                run = run with { CurrentPhase = runner.Phase };
                await _stateStore.UpdateRunAsync(run, ct);

                var result = await runner.ExecuteAsync(run, ct);
                await _stateStore.SavePhaseResultAsync(run.Id, runner.Phase, result, ct);

                if (!result.Success)
                {
                    run = run with { Status = RunStatus.Failed, CompletedAt = DateTime.UtcNow };
                    await _stateStore.UpdateRunAsync(run, ct);
                    _logger.LogError("Phase {Phase} failed for run {RunId}: {Error}", runner.Phase, run.Id, result.ErrorMessage);
                    return run;
                }

                run = UpdateRunWithArtifactPath(run, runner.Phase, result.OutputPath);
                await _stateStore.UpdateRunAsync(run, ct);
            }

            run = run with { Status = RunStatus.Completed, CompletedAt = DateTime.UtcNow, CurrentPhase = RunPhase.Completed };
            await _stateStore.UpdateRunAsync(run, ct);
            _logger.LogInformation("Run {RunId} completed successfully", run.Id);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Run {RunId} failed with exception", run.Id);
            run = run with { Status = RunStatus.Failed, CompletedAt = DateTime.UtcNow };
            await _stateStore.UpdateRunAsync(run, ct);
            throw;
        }

        return run;
    }

    public async Task<Run> ResumeAsync(string runId, CancellationToken ct = default)
    {
        var run = await _stateStore.GetRunAsync(runId, ct) ?? throw new InvalidOperationException($"Run {runId} not found");
        return await ExecuteAsync(run.FeatureId, run.CurrentPhase, ct: ct);
    }

    private Run UpdateRunWithArtifactPath(Run run, RunPhase phase, string? path)
    {
        return phase switch
        {
            RunPhase.Spec => run with { SpecPath = path },
            RunPhase.Plan => run with { PlanPath = path },
            RunPhase.Review => run with { ReviewPath = path },
            RunPhase.Verify => run with { VerifyPath = path },
            RunPhase.Ship => run with { ShipPath = path },
            RunPhase.Learn => run with { LearnPath = path },
            RunPhase.Design => run with { SpecPath = path }, // Reuse SpecPath for design output
            _ => run
        };
    }
}

public interface IPhaseRunner
{
    RunPhase Phase { get; }
    Task<PhaseResult> ExecuteAsync(Run run, CancellationToken ct);
}