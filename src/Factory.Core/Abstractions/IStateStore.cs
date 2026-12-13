namespace Factory.Core.Abstractions;

using Factory.Core.Models;

public interface IStateStore
{
    Task<Run> CreateRunAsync(string featureId, string? repoPath = null, CancellationToken ct = default);
    Task<Run?> GetRunAsync(string runId, CancellationToken ct = default);
    Task<Run> UpdateRunAsync(Run run, CancellationToken ct = default);
    Task<IReadOnlyList<Run>> GetRunsAsync(string? featureId = null, RunStatus? status = null, CancellationToken ct = default);
    Task<PhaseResult> SavePhaseResultAsync(string runId, RunPhase phase, PhaseResult result, CancellationToken ct = default);
    Task<PhaseResult?> GetPhaseResultAsync(string runId, RunPhase phase, CancellationToken ct = default);
}

public interface IArtifactStore
{
    Task<string> SaveAsync(string runId, string phase, string name, string content, CancellationToken ct = default);
    Task<string?> LoadAsync(string runId, string phase, string name, CancellationToken ct = default);
    Task<IReadOnlyList<string>> ListAsync(string runId, string phase, CancellationToken ct = default);
}